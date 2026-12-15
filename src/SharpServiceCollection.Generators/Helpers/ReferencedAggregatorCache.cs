using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using SharpServiceCollection.InternalTypes;

namespace SharpServiceCollection.Helpers;

internal static class ReferencedAggregatorCache
{
    private sealed class AssemblyAggregatorSnapshot
    {
        public int RegistrationComputed;
        public bool RegistrationHasNonPublicContext;
        public ImmutableArray<AggregatorMethod> RegistrationMethods = ImmutableArray<AggregatorMethod>.Empty;

        public int OperationComputed;
        public bool OperationHasNonPublicContext;
        public ImmutableArray<AggregatorMethod> OperationMethods = ImmutableArray<AggregatorMethod>.Empty;
    }

    private sealed class SetCacheEntry
    {
        public required int RefHashCode { get; init; }
        public required WeakReference<IAssemblySymbol>[] Refs { get; init; }
        public required EquatableArray<AggregatorMethod> Methods { get; init; }
    }

    private const int SetCacheSize = 256;
    private const int SetCacheMask = SetCacheSize - 1;
    private const int ProbeWindow = 4;

    private static readonly ConditionalWeakTable<IAssemblySymbol, AssemblyAggregatorSnapshot> AssemblyCache = new();
    private static readonly SetCacheEntry?[] RegistrationSetCache = new SetCacheEntry?[SetCacheSize];
    private static readonly SetCacheEntry?[] OperationSetCache = new SetCacheEntry?[SetCacheSize];
    private static int _registrationEvictCounter;
    private static int _operationEvictCounter;

    internal static EquatableArray<AggregatorMethod> GetRegistrationAggregators(
        Compilation compilation,
        Action<IAssemblySymbol, List<AggregatorMethod>> nonPublicFallback,
        Func<IAssemblySymbol, (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext)> assemblyExtractor,
        CancellationToken cancellationToken) =>
        GetAggregatorsCore(
            compilation,
            RegistrationSetCache,
            ref _registrationEvictCounter,
            isRegistration: true,
            nonPublicFallback,
            assemblyExtractor,
            cancellationToken);

    internal static EquatableArray<AggregatorMethod> GetOperationAggregators(
        Compilation compilation,
        Action<IAssemblySymbol, List<AggregatorMethod>> nonPublicFallback,
        Func<IAssemblySymbol, (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext)> assemblyExtractor,
        CancellationToken cancellationToken) =>
        GetAggregatorsCore(
            compilation,
            OperationSetCache,
            ref _operationEvictCounter,
            isRegistration: false,
            nonPublicFallback,
            assemblyExtractor,
            cancellationToken);

    private static EquatableArray<AggregatorMethod> GetAggregatorsCore(
        Compilation compilation,
        SetCacheEntry?[] setCache,
        ref int evictCounter,
        bool isRegistration,
        Action<IAssemblySymbol, List<AggregatorMethod>> nonPublicFallback,
        Func<IAssemblySymbol, (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext)> assemblyExtractor,
        CancellationToken cancellationToken)
    {
        var refAsms = compilation.SourceModule.ReferencedAssemblySymbols;
        if (refAsms.IsDefaultOrEmpty)
        {
            return EquatableArray<AggregatorMethod>.Empty;
        }

        var refHashCode = ComputeReferenceHashCode(refAsms);
        var baseSlot = refHashCode & SetCacheMask;
        var emptySlot = -1;

        for (var probe = 0; probe < ProbeWindow; probe++)
        {
            var idx = (baseSlot + probe) & SetCacheMask;
            var entry = Volatile.Read(ref setCache[idx]);
            if (entry is null)
            {
                if (emptySlot < 0)
                {
                    emptySlot = idx;
                }

                continue;
            }

            if (entry.RefHashCode == refHashCode &&
                entry.Refs.Length == refAsms.Length &&
                ReferencesMatch(entry.Refs, refAsms))
            {
                return entry.Methods;
            }
        }

        var aggregators = new List<AggregatorMethod>();
        var visitedAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        var anyNonPublicContext = false;

        foreach (var assembly in refAsms)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (AggregatorGeneratorHelpers.IsSystemOrMicrosoftAssembly(assembly.Name) ||
                !visitedAssemblies.Add(assembly))
            {
                continue;
            }

            var (methods, hasNonPublic) = GetOrComputeAssemblySnapshot(assembly, isRegistration, assemblyExtractor);
            if (hasNonPublic)
            {
                anyNonPublicContext = true;
                nonPublicFallback(assembly, aggregators);
            }
            else if (methods.Length > 0)
            {
                for (var i = 0; i < methods.Length; i++)
                {
                    aggregators.Add(methods[i]);
                }
            }
        }

        aggregators.Sort(static (left, right) =>
        {
            var contextComparison = StringComparer.Ordinal.Compare(
                left.ContextTypeName,
                right.ContextTypeName);

            return contextComparison != 0
                ? contextComparison
                : StringComparer.Ordinal.Compare(left.SortKey, right.SortKey);
        });

        var result = aggregators.Count == 0
            ? EquatableArray<AggregatorMethod>.Empty
            : new EquatableArray<AggregatorMethod>(ImmutableArray.CreateRange(aggregators));

        if (!anyNonPublicContext)
        {
            var weakRefs = new WeakReference<IAssemblySymbol>[refAsms.Length];
            for (var i = 0; i < refAsms.Length; i++)
            {
                weakRefs[i] = new WeakReference<IAssemblySymbol>(refAsms[i]);
            }

            var targetSlot = emptySlot >= 0
                ? emptySlot
                : (baseSlot + ((Interlocked.Increment(ref evictCounter) & int.MaxValue) % ProbeWindow)) & SetCacheMask;
            Volatile.Write(ref setCache[targetSlot], new SetCacheEntry
            {
                RefHashCode = refHashCode,
                Refs = weakRefs,
                Methods = result
            });
        }

        return result;
    }

    private static (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext) GetOrComputeAssemblySnapshot(
        IAssemblySymbol assembly,
        bool isRegistration,
        Func<IAssemblySymbol, (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext)> extractor)
    {
        var snapshot = AssemblyCache.GetOrCreateValue(assembly);
        if (isRegistration)
        {
            if (Volatile.Read(ref snapshot.RegistrationComputed) == 1)
            {
                return (snapshot.RegistrationMethods, snapshot.RegistrationHasNonPublicContext);
            }

            var (methods, hasNonPublic) = extractor(assembly);
            snapshot.RegistrationMethods = methods;
            snapshot.RegistrationHasNonPublicContext = hasNonPublic;
            Volatile.Write(ref snapshot.RegistrationComputed, 1);
            return (methods, hasNonPublic);
        }
        else
        {
            if (Volatile.Read(ref snapshot.OperationComputed) == 1)
            {
                return (snapshot.OperationMethods, snapshot.OperationHasNonPublicContext);
            }

            var (methods, hasNonPublic) = extractor(assembly);
            snapshot.OperationMethods = methods;
            snapshot.OperationHasNonPublicContext = hasNonPublic;
            Volatile.Write(ref snapshot.OperationComputed, 1);
            return (methods, hasNonPublic);
        }
    }

    internal static bool IsPubliclyAccessible(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol arrayType:
                return IsPubliclyAccessible(arrayType.ElementType);
            case IPointerTypeSymbol pointerType:
                return IsPubliclyAccessible(pointerType.PointedAtType);
            case INamedTypeSymbol namedType:
                for (INamedTypeSymbol? cur = namedType; cur is not null; cur = cur.ContainingType)
                {
                    if (cur.IsFileLocal || cur.DeclaredAccessibility != Accessibility.Public)
                    {
                        return false;
                    }
                }

                foreach (var arg in namedType.TypeArguments)
                {
                    if (!IsPubliclyAccessible(arg))
                    {
                        return false;
                    }
                }

                return true;
            case IDynamicTypeSymbol:
                return true;
            default:
                return false;
        }
    }

    internal static bool IsMetadataType(ITypeSymbol type, string expectedName, string expectedNamespace)
    {
        if (type is not INamedTypeSymbol named ||
            named.Arity != 0 ||
            !string.Equals(named.Name, expectedName, StringComparison.Ordinal))
        {
            return false;
        }

        var ns = named.ContainingNamespace;
        var end = expectedNamespace.Length;
        while (end > 0)
        {
            if (ns is null || ns.IsGlobalNamespace)
            {
                return false;
            }

            var dot = expectedNamespace.LastIndexOf('.', end - 1);
            var start = dot + 1;
            var segLen = end - start;
            if (ns.Name.Length != segLen ||
                string.CompareOrdinal(expectedNamespace, start, ns.Name, 0, segLen) != 0)
            {
                return false;
            }

            ns = ns.ContainingNamespace;
            end = dot;
        }

        return ns is { IsGlobalNamespace: true };
    }

    private static int ComputeReferenceHashCode(ImmutableArray<IAssemblySymbol> refs)
    {
        unchecked
        {
            var hash = 17;
            for (var i = 0; i < refs.Length; i++)
            {
                hash = (hash * 31) + RuntimeHelpers.GetHashCode(refs[i]);
            }

            return hash;
        }
    }

    private static bool ReferencesMatch(WeakReference<IAssemblySymbol>[] cached, ImmutableArray<IAssemblySymbol> current)
    {
        for (var i = 0; i < cached.Length; i++)
        {
            if (!cached[i].TryGetTarget(out var target) || !ReferenceEquals(target, current[i]))
            {
                return false;
            }
        }

        return true;
    }
}
