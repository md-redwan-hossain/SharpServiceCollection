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
    private const string DisablePropertyName = "build_property.DisableServiceRegistrationItemDiscovery";
    private const string AttributesNamespaceName = "Attributes";
    private const string GeneratedSubnamespaceName = "Generated";

    private const string InterfaceName = nameof(IServiceRegistration);
    private const string AttributeName = nameof(ServiceRegistrationItemAttribute);
    private const string AttributeMetadataName =
        $"{LibraryNamespaceName}.{AttributesNamespaceName}.{AttributeName}";

    private const string AggregatorAttributeName = nameof(ServiceRegistrationAggregatorAttribute);
    private const string RootAttributeName = nameof(ServiceRegistrationRootAttribute);
    private const string DisableDiscoveryAttributeName = nameof(DisableServiceRegistrationItemDiscoveryAttribute);

    private const string GeneratedFileName = "SharpServiceCollection.ServiceRegistration.g.cs";
    private const string AggregatorGeneratedFileName = "SharpServiceCollection.ServiceRegistration.Aggregator.g.cs";
    private const string PriorityPropertyName = nameof(ServiceRegistrationItemAttribute.Priority);
    private const string RootPropertyName = "ServiceRegistrationRoot";
    private const string RegisterMethodPrefix = "RegisterAsync_";

    private const string ServiceCollectionMetadataName =
        "Microsoft.Extensions.DependencyInjection.IServiceCollection";

    private const string GeneratedNamespace = $"{LibraryNamespaceName}.{GeneratedSubnamespaceName}";
    private const string AggregatorNamePrefix = "ServiceRegistrationAggregator_";

    private static readonly DiagnosticDescriptor MustBeSealed = new(
        id: DiagnosticIds.ServiceRegistrationMustBeSealed,
        title: "Annotated class is not sealed",
        messageFormat: "Type '{0}' is decorated with [ServiceRegistrationItem] but is not sealed",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceRegistrationItem] must be sealed.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceRegistrationHelpAnchor));

    private static readonly DiagnosticDescriptor MustImplementInterface = new(
        id: DiagnosticIds.ServiceRegistrationMustImplementInterface,
        title: "Missing implementation of IServiceRegistration",
        messageFormat: "Type '{0}' must implement IServiceRegistration or IServiceRegistration<TContext>",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceRegistrationItem] must implement IServiceRegistration or IServiceRegistration<TContext>.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceRegistrationHelpAnchor));

    private static readonly DiagnosticDescriptor MustBeInstantiable = new(
        id: DiagnosticIds.ServiceRegistrationMustBeInstantiable,
        title: "ServiceRegistrationItem must be instantiable",
        messageFormat: "Type '{0}' must be non-generic, accessible, and have an accessible parameterless constructor",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceRegistrationItem] must be non-generic, public or internal, and provide an accessible parameterless constructor.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceRegistrationHelpAnchor));

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var isDisabled = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue(DisablePropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var isRoot = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue("build_property." + RootPropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var assemblyMeta = context.CompilationProvider
            .Select(static (compilation, cancellationToken) => ExtractAssemblyMeta(compilation, cancellationToken))
            .WithTrackingName("ServiceRegistration_AssemblyMeta");

        var analyzedCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeMetadataName,
                static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                static (ctx, cancellationToken) => AnalyzeClass(ctx, cancellationToken))
            .WithTrackingName("ServiceRegistration_AnalyzedCandidates");

        var effectiveDisabled = isDisabled
            .Combine(assemblyMeta.Select(static (meta, _) => meta.HasDisableDiscoveryAttribute))
            .Select(static (pair, _) => pair.Left || pair.Right);

        context.RegisterSourceOutput(
            analyzedCandidates
                .Select(static (a, _) => a.Diagnostics)
                .Where(static d => !d.IsEmpty)
                .Combine(effectiveDisabled),
            static (spc, input) =>
            {
                if (input.Right)
                {
                    return;
                }

                ReportDiagnostics(spc, input.Left);
            });

        var collectedDescriptors = analyzedCandidates
            .Select(static (a, _) => a.Descriptors)
            .Where(static d => !d.IsEmpty)
            .Collect()
            .Select(static (items, _) => new EquatableArray<EquatableArray<RegistrationDescriptor>>(items))
            .WithTrackingName("ServiceRegistration_CollectedDescriptors");

        var projectSource = assemblyMeta
            .Select(static (meta, _) => meta.AssemblyName)
            .Combine(collectedDescriptors)
            .Combine(effectiveDisabled);

        context.RegisterSourceOutput(
            projectSource,
            static (spc, input) =>
            {
                if (input.Right)
                {
                    return;
                }

                GenerateProjectAggregator(spc, input.Left.Left, input.Left.Right);
            });

        var effectiveIsRoot = isRoot
            .Combine(assemblyMeta.Select(static (meta, _) => meta.HasRootAttribute))
            .Combine(effectiveDisabled)
            .Select(static (triple, _) => !triple.Right && (triple.Left.Left || triple.Left.Right));

        var referencedAggregators = context.CompilationProvider
            .Combine(effectiveIsRoot)
            .Select(static (pair, cancellationToken) =>
                pair.Right
                    ? FindReferencedAggregators(pair.Left, cancellationToken)
                    : EquatableArray<AggregatorMethod>.Empty)
            .WithTrackingName("ServiceRegistration_ReferencedAggregators");

        var rootSource = assemblyMeta
            .Select(static (meta, _) => meta.AssemblyName)
            .Combine(collectedDescriptors)
            .Combine(referencedAggregators)
            .Combine(effectiveIsRoot);

        context.RegisterSourceOutput(
            rootSource,
            static (spc, input) =>
            {
                if (!input.Right)
                {
                    return;
                }

                GenerateRootExtensions(
                    spc,
                    input.Left.Left.Left,
                    input.Left.Left.Right,
                    input.Left.Right);
            });
    }

    private static AssemblyRegistrationMeta ExtractAssemblyMeta(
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

            if (AggregatorGeneratorHelpers.IsLibraryAttribute(attributeClass, RootAttributeName))
            {
                hasRootAttribute = true;
            }
            else if (AggregatorGeneratorHelpers.IsLibraryAttribute(attributeClass, DisableDiscoveryAttributeName))
            {
                hasDisableDiscoveryAttribute = true;
            }
        }

        return new AssemblyRegistrationMeta
        {
            AssemblyName = compilation.AssemblyName,
            HasRootAttribute = hasRootAttribute,
            HasDisableDiscoveryAttribute = hasDisableDiscoveryAttribute
        };
    }

    private static RegistrationAnalysis AnalyzeClass(
        GeneratorAttributeSyntaxContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (context.TargetSymbol is not INamedTypeSymbol classSymbol || classSymbol.TypeKind != TypeKind.Class)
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
            if (AggregatorGeneratorHelpers.IsLibraryInterface(implementedInterface, InterfaceName))
            {
                hasServiceRegistration = true;
                break;
            }
        }

        var isInstantiable = AggregatorGeneratorHelpers.IsInstantiableFromGeneratedCode(classSymbol);

        if (!classSymbol.IsSealed || !hasServiceRegistration || !isInstantiable)
        {
            var diagnostics = ImmutableArray.CreateBuilder<PendingDiagnostic>(3);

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

            if (!isInstantiable)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceRegistrationMustBeInstantiable,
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
        var priority = AggregatorGeneratorHelpers.GetPriority(context.Attributes, PriorityPropertyName);
        var descriptors = ImmutableArray.CreateBuilder<RegistrationDescriptor>(2);
        var extraDiagnostics = ImmutableArray.CreateBuilder<PendingDiagnostic>();

        foreach (var implementedInterface in interfaces)
        {
            if (!AggregatorGeneratorHelpers.IsLibraryInterface(implementedInterface, InterfaceName))
            {
                continue;
            }

            string? contextTypeName = null;
            string? contextCastTypeName = null;
            if (implementedInterface.Arity == 1)
            {
                var contextType = implementedInterface.TypeArguments[0];
                if (AggregatorGeneratorHelpers.ContainsErrorType(contextType))
                {
                    continue;
                }

                if (!AggregatorGeneratorHelpers.IsPubliclyAccessibleType(contextType))
                {
                    extraDiagnostics.Add(new PendingDiagnostic
                    {
                        DiagnosticId = DiagnosticIds.ServiceRegistrationMustBeInstantiable,
                        Location = location,
                        Arg0 = classSymbol.Name
                    });
                    continue;
                }

                contextTypeName = AggregatorGeneratorHelpers.FormatCanonicalContextType(contextType);
                contextCastTypeName = AggregatorGeneratorHelpers.FormatExactContextCastType(contextType);
            }

            descriptors.Add(new RegistrationDescriptor
            {
                ImplementationTypeName = implementationTypeName,
                ContextTypeName = contextTypeName,
                ContextCastTypeName = contextCastTypeName,
                Priority = priority
            });
        }

        return new RegistrationAnalysis
        {
            Descriptors = new EquatableArray<RegistrationDescriptor>(descriptors.ToImmutable()),
            Diagnostics = extraDiagnostics.Count == 0
                ? EquatableArray<PendingDiagnostic>.Empty
                : new EquatableArray<PendingDiagnostic>(extraDiagnostics.ToImmutable())
        };
    }

    private static void ReportDiagnostics(
        SourceProductionContext context,
        EquatableArray<PendingDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            var descriptor = diagnostic.DiagnosticId switch
            {
                DiagnosticIds.ServiceRegistrationMustBeSealed => MustBeSealed,
                DiagnosticIds.ServiceRegistrationMustImplementInterface => MustImplementInterface,
                _ => MustBeInstantiable
            };
            context.ReportDiagnostic(Diagnostic.Create(
                descriptor,
                diagnostic.Location?.ToLocation(),
                diagnostic.Arg0));
        }
    }

    private static void GenerateProjectAggregator(
        SourceProductionContext context,
        string? assemblyName,
        EquatableArray<EquatableArray<RegistrationDescriptor>> descriptorGroups)
    {
        var descriptors = AggregatorGeneratorHelpers.FlattenDescriptors(descriptorGroups);
        if (descriptors.Count == 0 || assemblyName is null || string.IsNullOrWhiteSpace(assemblyName))
        {
            return;
        }

        var aggregatorName = AggregatorNamePrefix + AssemblyNameSanitizer.SanitizeUnique(assemblyName);
        var source = ServiceRegistrationEmitter.BuildAggregatorSource(aggregatorName, descriptors);
        context.AddSource(AggregatorGeneratedFileName, source);
    }

    private static void GenerateRootExtensions(
        SourceProductionContext context,
        string? assemblyName,
        EquatableArray<EquatableArray<RegistrationDescriptor>> descriptorGroups,
        EquatableArray<AggregatorMethod> referencedAggregators)
    {
        var localDescriptors = AggregatorGeneratorHelpers.FlattenDescriptors(descriptorGroups);

        if (localDescriptors.Count == 0 && referencedAggregators.IsEmpty)
        {
            return;
        }

        var source = ServiceRegistrationEmitter.BuildRootSource(
            assemblyName,
            localDescriptors,
            referencedAggregators);
        context.AddSource(GeneratedFileName, source);
    }

    private static EquatableArray<AggregatorMethod> FindReferencedAggregators(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var serviceCollectionSymbol = compilation.GetTypeByMetadataName(ServiceCollectionMetadataName);
        if (serviceCollectionSymbol is null)
        {
            return EquatableArray<AggregatorMethod>.Empty;
        }

        return ReferencedAggregatorCache.GetRegistrationAggregators(
            compilation,
            (assembly, methods) =>
            {
                var aggregatorType = ResolveAggregatorType(assembly);
                if (aggregatorType is not null && HasAggregatorAttribute(aggregatorType))
                {
                    TryCollectAggregatorMethods(aggregatorType, compilation, serviceCollectionSymbol, methods);
                }
            },
            static assembly => ExtractCachedAssemblyAggregators(assembly),
            cancellationToken);
    }

    private static INamedTypeSymbol? ResolveAggregatorType(IAssemblySymbol assembly)
    {
        var uniqueMetadataName =
            $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.SanitizeUnique(assembly.Name)}";
        var aggregatorType = assembly.GetTypeByMetadataName(uniqueMetadataName);
        if (aggregatorType is null)
        {
            var legacyMetadataName =
                $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.Sanitize(assembly.Name)}";
            if (!string.Equals(legacyMetadataName, uniqueMetadataName, StringComparison.Ordinal))
            {
                aggregatorType = assembly.GetTypeByMetadataName(legacyMetadataName);
            }
        }

        return aggregatorType;
    }

    private static (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext) ExtractCachedAssemblyAggregators(
        IAssemblySymbol assembly)
    {
        var aggregatorType = ResolveAggregatorType(assembly);
        if (aggregatorType is null || !HasAggregatorAttribute(aggregatorType))
        {
            return (ImmutableArray<AggregatorMethod>.Empty, false);
        }

        var methods = new List<AggregatorMethod>();
        if (!TryCollectAggregatorMethods(aggregatorType, compilation: null, serviceCollectionSymbol: null, methods))
        {
            return (ImmutableArray<AggregatorMethod>.Empty, true);
        }

        return (methods.Count == 0 ? ImmutableArray<AggregatorMethod>.Empty : ImmutableArray.CreateRange(methods), false);
    }

    private static bool HasAggregatorAttribute(INamedTypeSymbol type)
    {
        foreach (var attribute in type.GetAttributes())
        {
            if (attribute.AttributeClass is { } attributeClass &&
                AggregatorGeneratorHelpers.IsLibraryAttribute(attributeClass, AggregatorAttributeName))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryCollectAggregatorMethods(
        INamedTypeSymbol aggregator,
        Compilation? compilation,
        INamedTypeSymbol? serviceCollectionSymbol,
        List<AggregatorMethod> methods)
    {
        if (compilation is null)
        {
            if (!ReferencedAggregatorCache.IsPubliclyAccessible(aggregator))
            {
                return false;
            }
        }
        else if (!compilation.IsSymbolAccessibleWithin(aggregator, compilation.Assembly))
        {
            return true;
        }

        var aggregatorTypeName = aggregator.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        foreach (var member in aggregator.GetMembers())
        {
            if (member is not IMethodSymbol
                {
                    IsStatic: true,
                    DeclaredAccessibility: Accessibility.Public,
                    Parameters.Length: 1 or 2
                } registrationMethod ||
                !AggregatorGeneratorHelpers.TryGetPriority(registrationMethod.Name, RegisterMethodPrefix, out var priority))
            {
                continue;
            }

            var firstParamType = registrationMethod.Parameters[0].Type;
            var matchesServiceCollection = serviceCollectionSymbol is not null
                ? SymbolEqualityComparer.Default.Equals(firstParamType, serviceCollectionSymbol)
                : ReferencedAggregatorCache.IsMetadataType(
                    firstParamType,
                    "IServiceCollection",
                    "Microsoft.Extensions.DependencyInjection");
            if (!matchesServiceCollection)
            {
                continue;
            }

            string? contextTypeName = null;
            if (registrationMethod.Parameters.Length == 2)
            {
                var contextType = registrationMethod.Parameters[1].Type;
                if (AggregatorGeneratorHelpers.ContainsErrorType(contextType))
                {
                    continue;
                }

                if (compilation is null)
                {
                    if (!ReferencedAggregatorCache.IsPubliclyAccessible(contextType))
                    {
                        return false;
                    }
                }
                else if (!compilation.IsSymbolAccessibleWithin(contextType, compilation.Assembly))
                {
                    continue;
                }

                contextTypeName = AggregatorGeneratorHelpers.FormatCanonicalContextType(contextType);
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

        return true;
    }

    private readonly record struct AssemblyRegistrationMeta
    {
        public required string? AssemblyName { get; init; }
        public required bool HasRootAttribute { get; init; }
        public required bool HasDisableDiscoveryAttribute { get; init; }
    }
}
