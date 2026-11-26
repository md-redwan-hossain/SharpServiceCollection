using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Constants;
using SharpServiceCollection.Helpers;
using SharpServiceCollection.Interfaces;
using SharpServiceCollection.InternalTypes;

namespace SharpServiceCollection.Generators;

[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator
{
    private const string LibraryNamespaceName = "SharpServiceCollection";
    private const string DisablePropertyName =
        "build_property.DisableServiceRegistrationItemDiscovery";
    private const string AttributesNamespaceName = "Attributes";
    private const string InterfacesNamespaceName = "Interfaces";
    private const string GeneratedSubnamespaceName = "Generated";

    private const string InterfaceName = nameof(IServiceRegistration);
    private const string AttributeName = nameof(ServiceRegistrationItemAttribute);
    private const string AttributeMetadataName =
        $"{LibraryNamespaceName}.{AttributesNamespaceName}.{AttributeName}";

    private const string AggregatorAttributeName =
        nameof(ServiceRegistrationAggregatorAttribute);
    private const string RootAttributeName =
        nameof(ServiceRegistrationRootAttribute);
    private const string DisableDiscoveryAttributeName =
        nameof(DisableServiceRegistrationItemDiscoveryAttribute);

    private const string GeneratedFileName = "SharpServiceCollection.ServiceRegistration.g.cs";
    private const string AggregatorGeneratedFileName = "SharpServiceCollection.ServiceRegistration.Aggregator.g.cs";
    private const string PriorityPropertyName = "Priority";
    private const string RootPropertyName = "ServiceRegistrationRoot";
    private const string RegisterMethodName = "RegisterAsync";

    private const string ServiceCollectionMetadataName =
        "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string CancellationTokenMetadataName =
        "global::System.Threading.CancellationToken";

    private const string GeneratedNamespace =
        $"{LibraryNamespaceName}.{GeneratedSubnamespaceName}";
    private const string AggregatorNamePrefix = "ServiceRegistrationAggregator_";

    private const string ServiceRegistrationMustBeSealedTitle = "Annotated class is not sealed";

    private const string ServiceRegistrationMustBeSealedDescription =
        "Types annotated with [ServiceRegistrationItem] must be sealed.";

    private const string ServiceRegistrationItemMustImplementInterfaceTitle =
        "Missing implementation of IServiceRegistration";

    private const string ServiceRegistrationMustImplementInterfaceDescription =
        "Types annotated with [ServiceRegistrationItem] must implement IServiceRegistration or IServiceRegistration<TContext>.";

    private static readonly DiagnosticDescriptor MustBeSealed = new(
        id: DiagnosticIds.ServiceRegistrationMustBeSealed,
        title: ServiceRegistrationMustBeSealedTitle,
        messageFormat: "Type '{0}' is decorated with [ServiceRegistrationItem] but is not sealed",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: ServiceRegistrationMustBeSealedDescription,
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, "service-registration"));

    private static readonly DiagnosticDescriptor MustImplementInterface = new(
        id: DiagnosticIds.ServiceRegistrationMustImplementInterface,
        title: ServiceRegistrationItemMustImplementInterfaceTitle,
        messageFormat: "Type '{0}' must implement IServiceRegistration or IServiceRegistration<TContext>",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: ServiceRegistrationMustImplementInterfaceDescription,
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, "service-registration"));

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var isDisabled = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue(DisablePropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var isRoot = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue(
                    "build_property." + RootPropertyName,
                    out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var compilationMeta = context.CompilationProvider
            .Select(static (compilation, ct) => ExtractCompilationMeta(compilation, ct));

        var analyzedCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeMetadataName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => AnalyzeClass(ctx, ct));

        var effectiveDisabled = isDisabled
            .Combine(compilationMeta.Select(static (meta, _) => meta.HasDisableDiscoveryAttribute))
            .Select(static (pair, _) => pair.Left || pair.Right);

        context.RegisterSourceOutput(
            analyzedCandidates.Combine(effectiveDisabled),
            static (spc, input) =>
            {
                if (input.Right)
                {
                    return;
                }

                ReportDiagnostics(spc, input.Left);
            });

        var collectedCandidates = analyzedCandidates
            .Collect()
            .Select(static (items, _) => new EquatableArray<RegistrationAnalysis>(items));

        var projectSource = compilationMeta
            .Select(static (meta, _) => meta.AssemblyName)
            .Combine(collectedCandidates)
            .Combine(effectiveDisabled);

        context.RegisterSourceOutput(
            projectSource,
            static (spc, input) =>
            {
                if (input.Right)
                {
                    return;
                }

                GenerateProjectAggregator(
                    spc,
                    input.Left.Left,
                    input.Left.Right);
            });

        var rootSource = compilationMeta
            .Combine(collectedCandidates)
            .Combine(isRoot)
            .Combine(effectiveDisabled);

        context.RegisterSourceOutput(
            rootSource,
            static (spc, input) =>
            {
                var meta = input.Left.Left.Left;
                var effectiveIsRoot = input.Left.Right || meta.HasRootAttribute;
                if (input.Right || !effectiveIsRoot)
                {
                    return;
                }

                GenerateRootExtensions(
                    spc,
                    meta,
                    input.Left.Left.Right);
            });
    }

    private static CompilationRegistrationMeta ExtractCompilationMeta(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var hasRootAttribute = false;
        var hasDisableDiscoveryAttribute = false;

        foreach (var attribute in compilation.Assembly.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is null)
            {
                continue;
            }

            if (IsLibraryAttribute(attributeClass, RootAttributeName))
            {
                hasRootAttribute = true;
            }
            else if (IsLibraryAttribute(attributeClass, DisableDiscoveryAttributeName))
            {
                hasDisableDiscoveryAttribute = true;
            }
        }

        var referencedAggregators = FindReferencedAggregators(compilation, cancellationToken);

        return new CompilationRegistrationMeta
        {
            AssemblyName = compilation.AssemblyName,
            HasRootAttribute = hasRootAttribute,
            HasDisableDiscoveryAttribute = hasDisableDiscoveryAttribute,
            ReferencedAggregators = new EquatableArray<AggregatorMethod>(
                ImmutableArray.CreateRange(referencedAggregators))
        };
    }

    private static bool IsLibraryAttribute(INamedTypeSymbol attributeClass, string expectedName)
    {
        if (attributeClass.Name != expectedName)
        {
            return false;
        }

        var attributesNamespace = attributeClass.ContainingNamespace;
        var libraryNamespace = attributesNamespace.ContainingNamespace;

        return attributesNamespace.Name == AttributesNamespaceName &&
               libraryNamespace.Name == LibraryNamespaceName &&
               libraryNamespace.ContainingNamespace.IsGlobalNamespace;
    }

    private static RegistrationAnalysis AnalyzeClass(
        GeneratorAttributeSyntaxContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (context.TargetSymbol is not INamedTypeSymbol classSymbol)
        {
            return new RegistrationAnalysis
            {
                Descriptors = EquatableArray<RegistrationDescriptor>.Empty,
                Diagnostics = EquatableArray<PendingDiagnostic>.Empty
            };
        }

        var location = SourceLocationInfo.From(
            classSymbol.Locations.Length == 0 ? null : classSymbol.Locations[0]);
        var interfaces = classSymbol.AllInterfaces;
        var hasServiceRegistration = false;

        foreach (var implementedInterface in interfaces)
        {
            if (IsServiceRegistrationInterface(implementedInterface))
            {
                hasServiceRegistration = true;
                break;
            }
        }

        if (!classSymbol.IsSealed || !hasServiceRegistration)
        {
            var diagnostics = ImmutableArray.CreateBuilder<PendingDiagnostic>(2);

            if (!classSymbol.IsSealed)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceRegistrationMustBeSealed,
                    Location = location,
                    Arg0 = classSymbol.Name
                });
            }

            if (!hasServiceRegistration)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceRegistrationMustImplementInterface,
                    Location = location,
                    Arg0 = classSymbol.Name
                });
            }

            return new RegistrationAnalysis
            {
                Descriptors = EquatableArray<RegistrationDescriptor>.Empty,
                Diagnostics = new EquatableArray<PendingDiagnostic>(diagnostics.ToImmutable())
            };
        }

        var implementationTypeName = classSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var priority = GetPriority(classSymbol);
        var descriptors = ImmutableArray.CreateBuilder<RegistrationDescriptor>(2);

        foreach (var implementedInterface in interfaces)
        {
            if (!IsServiceRegistrationInterface(implementedInterface))
            {
                continue;
            }

            var contextTypeName = implementedInterface.Arity == 1
                ? implementedInterface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                : null;

            descriptors.Add(new RegistrationDescriptor
            {
                ImplementationTypeName = implementationTypeName,
                ContextTypeName = contextTypeName,
                Priority = priority
            });
        }

        return new RegistrationAnalysis
        {
            Descriptors = new EquatableArray<RegistrationDescriptor>(descriptors.ToImmutable()),
            Diagnostics = EquatableArray<PendingDiagnostic>.Empty
        };
    }

    private static bool IsServiceRegistrationInterface(INamedTypeSymbol interfaceSymbol)
    {
        if (interfaceSymbol.Name != InterfaceName || interfaceSymbol.Arity is not (0 or 1))
        {
            return false;
        }

        var interfacesNamespace = interfaceSymbol.ContainingNamespace;
        var libraryNamespace = interfacesNamespace.ContainingNamespace;

        return interfacesNamespace.Name == InterfacesNamespaceName &&
               libraryNamespace.Name == LibraryNamespaceName &&
               libraryNamespace.ContainingNamespace.IsGlobalNamespace;
    }

    private static int GetPriority(INamedTypeSymbol classSymbol)
    {
        foreach (var attribute in classSymbol.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat) !=
                $"global::{AttributeMetadataName}")
            {
                continue;
            }

            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == PriorityPropertyName)
                {
                    return argument.Value.Value switch
                    {
                        int value => value,
                        uint value when value <= int.MaxValue => (int)value,
                        _ => 0
                    };
                }
            }

            break;
        }

        return 0;
    }

    private static void ReportDiagnostics(
        SourceProductionContext context,
        RegistrationAnalysis analysis)
    {
        foreach (var diagnostic in analysis.Diagnostics)
        {
            var descriptor = diagnostic.DiagnosticId == DiagnosticIds.ServiceRegistrationMustBeSealed
                ? MustBeSealed
                : MustImplementInterface;
            context.ReportDiagnostic(Diagnostic.Create(
                descriptor,
                diagnostic.Location?.ToLocation(),
                diagnostic.Arg0));
        }
    }

    private static void GenerateProjectAggregator(
        SourceProductionContext context,
        string? assemblyName,
        EquatableArray<RegistrationAnalysis> analyses)
    {
        var descriptors = GetDescriptors(analyses);
        if (descriptors.Count == 0 || assemblyName is null || string.IsNullOrWhiteSpace(assemblyName))
        {
            return;
        }

        var aggregatorName = AggregatorNamePrefix + AssemblyNameSanitizer.SanitizeIdentifier(assemblyName);
        var source = ServiceRegistrationEmitter.BuildAggregatorSource(aggregatorName, descriptors);
        context.AddSource(AggregatorGeneratedFileName, source);
    }

    private static void GenerateRootExtensions(
        SourceProductionContext context,
        CompilationRegistrationMeta meta,
        EquatableArray<RegistrationAnalysis> analyses)
    {
        var localDescriptors = GetDescriptors(analyses);

        if (localDescriptors.Count == 0 && meta.ReferencedAggregators.IsEmpty)
        {
            return;
        }

        var source = ServiceRegistrationEmitter.BuildRootSource(
            meta.AssemblyName,
            localDescriptors,
            meta.ReferencedAggregators);
        context.AddSource(GeneratedFileName, source);
    }

    private static List<RegistrationDescriptor> GetDescriptors(
        EquatableArray<RegistrationAnalysis> analyses)
    {
        var descriptors = new List<RegistrationDescriptor>();

        foreach (var analysis in analyses)
        {
            if (analysis.HasDescriptors)
            {
                descriptors.AddRange(analysis.Descriptors);
            }
        }

        descriptors.Sort(CompareDescriptors);
        return descriptors;
    }

    private static List<AggregatorMethod> FindReferencedAggregators(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var aggregators = new List<AggregatorMethod>();
        var visitedAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!visitedAssemblies.Add(assembly))
            {
                continue;
            }

            var expectedMetadataName =
                $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.SanitizeIdentifier(assembly.Name)}";
            var aggregatorType = assembly.GetTypeByMetadataName(expectedMetadataName);
            if (aggregatorType is not null && HasAggregatorAttribute(aggregatorType))
            {
                AddAggregatorMethods(aggregatorType, aggregators);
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

        return aggregators;
    }

    private static bool HasAggregatorAttribute(INamedTypeSymbol type)
    {
        foreach (var attribute in type.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is null || attributeClass.Name != AggregatorAttributeName)
            {
                continue;
            }

            var attributesNamespace = attributeClass.ContainingNamespace;
            var libraryNamespace = attributesNamespace.ContainingNamespace;

            if (attributesNamespace.Name == AttributesNamespaceName &&
                libraryNamespace.Name == LibraryNamespaceName &&
                libraryNamespace.ContainingNamespace.IsGlobalNamespace)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddAggregatorMethods(
        INamedTypeSymbol aggregator,
        List<AggregatorMethod> methods)
    {
        var aggregatorTypeName = aggregator.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        foreach (var member in aggregator.GetMembers())
        {
            if (member is not IMethodSymbol
                {
                    IsStatic: true,
                    DeclaredAccessibility: Accessibility.Public,
                    Parameters.Length: 1 or 2 or 3
                } registrationMethod ||
                !TryGetPriority(registrationMethod.Name, out var priority) ||
                registrationMethod.Parameters[0].Type.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat) != ServiceCollectionMetadataName)
            {
                continue;
            }

            string? contextTypeName;
            if (registrationMethod.Parameters.Length == 1)
            {
                contextTypeName = null;
            }
            else if (registrationMethod.Parameters.Length == 2)
            {
                var secondType = registrationMethod.Parameters[1].Type.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat);
                contextTypeName = secondType == CancellationTokenMetadataName ? null : secondType;
            }
            else
            {
                var thirdType = registrationMethod.Parameters[2].Type.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat);
                if (thirdType != CancellationTokenMetadataName)
                {
                    continue;
                }

                contextTypeName = registrationMethod.Parameters[1].Type.ToDisplayString(
                    SymbolDisplayFormat.FullyQualifiedFormat);
            }

            methods.Add(new AggregatorMethod
            {
                AggregatorTypeName = aggregatorTypeName,
                MethodName = registrationMethod.Name,
                ContextTypeName = contextTypeName,
                Priority = priority,
                SortKey = $"{aggregatorTypeName}.{registrationMethod.Name}"
            });
        }
    }

    private static bool TryGetPriority(string methodName, out int priority)
    {
        const string prefix = RegisterMethodName + "_";
        if (!methodName.StartsWith(prefix, StringComparison.Ordinal))
        {
            priority = 0;
            return false;
        }

        var priorityStart = prefix.Length;
        var priorityEnd = methodName.IndexOf('_', priorityStart);
        var priorityText = priorityEnd < 0
            ? methodName.Substring(priorityStart)
            : methodName.Substring(priorityStart, priorityEnd - priorityStart);

        const string negPrefix = "neg";
        if (priorityText.StartsWith(negPrefix, StringComparison.Ordinal) &&
            long.TryParse(priorityText.Substring(negPrefix.Length), out var magnitude))
        {
            if (magnitude == (long)int.MaxValue + 1)
            {
                priority = int.MinValue;
                return true;
            }

            if (magnitude is >= 0 and <= int.MaxValue)
            {
                priority = -(int)magnitude;
                return true;
            }
        }

        return int.TryParse(priorityText, out priority);
    }

    private static int CompareDescriptors(
        RegistrationDescriptor left,
        RegistrationDescriptor right)
    {
        var priorityComparison = left.Priority.CompareTo(right.Priority);

        return priorityComparison != 0
            ? priorityComparison
            : StringComparer.Ordinal.Compare(
                left.ImplementationTypeName,
                right.ImplementationTypeName);
    }

    private readonly record struct CompilationRegistrationMeta
    {
        public required string? AssemblyName { get; init; }
        public required bool HasRootAttribute { get; init; }
        public required bool HasDisableDiscoveryAttribute { get; init; }
        public required EquatableArray<AggregatorMethod> ReferencedAggregators { get; init; }
    }
}
