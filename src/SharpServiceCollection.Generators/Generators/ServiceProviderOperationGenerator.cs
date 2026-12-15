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
public sealed class ServiceProviderOperationGenerator : IIncrementalGenerator
{
    private const string LibraryNamespaceName = "SharpServiceCollection";
    private const string DisablePropertyName = "build_property.DisableServiceProviderOperationItemDiscovery";
    private const string AttributesNamespaceName = "Attributes";
    private const string GeneratedSubnamespaceName = "Generated";

    private const string InterfaceName = nameof(IServiceProviderOperation);
    private const string AttributeName = nameof(ServiceProviderOperationItemAttribute);
    private const string AttributeMetadataName =
        $"{LibraryNamespaceName}.{AttributesNamespaceName}.{AttributeName}";

    private const string AggregatorAttributeName = nameof(ServiceProviderOperationAggregatorAttribute);
    private const string RootAttributeName = nameof(ServiceProviderOperationRootAttribute);
    private const string DisableDiscoveryAttributeName = nameof(DisableServiceProviderOperationItemDiscoveryAttribute);

    private const string GeneratedFileName = "SharpServiceCollection.ServiceProviderOperation.g.cs";
    private const string AggregatorGeneratedFileName = "SharpServiceCollection.ServiceProviderOperation.Aggregator.g.cs";
    private const string PriorityPropertyName = nameof(ServiceProviderOperationItemAttribute.Priority);
    private const string RootPropertyName = "ServiceProviderOperationRoot";
    private const string ExecuteMethodPrefix = "ExecuteAsync_";

    private const string ServiceProviderMetadataName = "System.IServiceProvider";
    private const string CancellationTokenMetadataName = "System.Threading.CancellationToken";
    private const string CancellationTokenFullName = "global::System.Threading.CancellationToken";
    private const string ServiceProviderExtensionsMetadataName =
        "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";
    private const string CreateAsyncScopeMethodName = "CreateAsyncScope";

    private const string GeneratedNamespace = $"{LibraryNamespaceName}.{GeneratedSubnamespaceName}";
    private const string AggregatorNamePrefix = "ServiceProviderOperationAggregator_";

    private static readonly DiagnosticDescriptor MustBeSealed = new(
        id: DiagnosticIds.ServiceProviderOperationMustBeSealed,
        title: "Annotated class is not sealed",
        messageFormat: "Type '{0}' is decorated with [ServiceProviderOperationItem] but is not sealed",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceProviderOperationItem] must be sealed.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceProviderOperationHelpAnchor));

    private static readonly DiagnosticDescriptor MustImplementInterface = new(
        id: DiagnosticIds.ServiceProviderOperationMustImplementInterface,
        title: "Missing implementation of IServiceProviderOperation",
        messageFormat: "Type '{0}' must implement IServiceProviderOperation or IServiceProviderOperation<TContext>",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceProviderOperationItem] must implement IServiceProviderOperation or IServiceProviderOperation<TContext>.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceProviderOperationHelpAnchor));

    private static readonly DiagnosticDescriptor MustBeInstantiable = new(
        id: DiagnosticIds.ServiceProviderOperationMustBeInstantiable,
        title: "ServiceProviderOperationItem must be instantiable",
        messageFormat: "Type '{0}' must be non-generic, accessible, and have an accessible parameterless constructor",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceProviderOperationItem] must be non-generic, public or internal, and provide an accessible parameterless constructor.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceProviderOperationHelpAnchor));

    private static readonly DiagnosticDescriptor ContextCannotBeCancellationToken = new(
        id: DiagnosticIds.ServiceProviderOperationContextCannotBeCancellationToken,
        title: "IServiceProviderOperation<TContext> cannot use CancellationToken as TContext",
        messageFormat: "Type '{0}' cannot implement IServiceProviderOperation<CancellationToken> because CancellationToken is already passed to ExecuteAsync",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Use IServiceProviderOperation instead of IServiceProviderOperation<CancellationToken> because CancellationToken is already a parameter on ExecuteAsync.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.ServiceProviderOperationHelpAnchor));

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
            .WithTrackingName("ServiceProviderOperation_AssemblyMeta");

        var analyzedCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeMetadataName,
                static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
                static (ctx, cancellationToken) => AnalyzeClass(ctx, cancellationToken))
            .WithTrackingName("ServiceProviderOperation_AnalyzedCandidates");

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
            .WithTrackingName("ServiceProviderOperation_CollectedDescriptors");

        var projectSource = assemblyMeta
            .Select(static (meta, _) => new AggregatorBuildInfo
            {
                AssemblyName = meta.AssemblyName,
                SupportsAsyncScope = meta.SupportsAsyncScope
            })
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

                GenerateProjectAggregator(
                    spc,
                    input.Left.Left.AssemblyName,
                    input.Left.Left.SupportsAsyncScope,
                    input.Left.Right);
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
            .WithTrackingName("ServiceProviderOperation_ReferencedAggregators");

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

    private static AssemblyOperationMeta ExtractAssemblyMeta(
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

        return new AssemblyOperationMeta
        {
            AssemblyName = compilation.AssemblyName,
            HasRootAttribute = hasRootAttribute,
            HasDisableDiscoveryAttribute = hasDisableDiscoveryAttribute,
            SupportsAsyncScope = HasCreateAsyncScope(compilation)
        };
    }

    private static bool HasCreateAsyncScope(Compilation compilation)
    {
        var extensionsType = compilation.GetTypeByMetadataName(ServiceProviderExtensionsMetadataName);
        var serviceProviderSymbol = compilation.GetTypeByMetadataName(ServiceProviderMetadataName);
        if (extensionsType is null || serviceProviderSymbol is null)
        {
            return false;
        }

        foreach (var member in extensionsType.GetMembers(CreateAsyncScopeMethodName))
        {
            if (member is IMethodSymbol
                {
                    IsStatic: true,
                    DeclaredAccessibility: Accessibility.Public,
                    Parameters.Length: 1
                } method &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, serviceProviderSymbol))
            {
                return true;
            }
        }

        return false;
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
        var hasOperationInterface = false;

        foreach (var implementedInterface in interfaces)
        {
            if (AggregatorGeneratorHelpers.IsLibraryInterface(implementedInterface, InterfaceName))
            {
                hasOperationInterface = true;
                break;
            }
        }

        var isInstantiable = AggregatorGeneratorHelpers.IsInstantiableFromGeneratedCode(classSymbol);

        if (!classSymbol.IsSealed || !hasOperationInterface || !isInstantiable)
        {
            var diagnostics = ImmutableArray.CreateBuilder<PendingDiagnostic>(3);

            if (!classSymbol.IsSealed)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceProviderOperationMustBeSealed,
                    Location = location,
                    Arg0 = classSymbol.Name
                });
            }

            if (!hasOperationInterface)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceProviderOperationMustImplementInterface,
                    Location = location,
                    Arg0 = classSymbol.Name
                });
            }

            if (!isInstantiable)
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.ServiceProviderOperationMustBeInstantiable,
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
                        DiagnosticId = DiagnosticIds.ServiceProviderOperationMustBeInstantiable,
                        Location = location,
                        Arg0 = classSymbol.Name
                    });
                    continue;
                }

                contextTypeName = AggregatorGeneratorHelpers.FormatCanonicalContextType(contextType);
                if (contextTypeName == CancellationTokenFullName)
                {
                    extraDiagnostics.Add(new PendingDiagnostic
                    {
                        DiagnosticId = DiagnosticIds.ServiceProviderOperationContextCannotBeCancellationToken,
                        Location = location,
                        Arg0 = classSymbol.Name
                    });
                    continue;
                }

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
                DiagnosticIds.ServiceProviderOperationMustBeSealed => MustBeSealed,
                DiagnosticIds.ServiceProviderOperationMustImplementInterface => MustImplementInterface,
                DiagnosticIds.ServiceProviderOperationContextCannotBeCancellationToken => ContextCannotBeCancellationToken,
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
        bool supportsAsyncScope,
        EquatableArray<EquatableArray<RegistrationDescriptor>> descriptorGroups)
    {
        var descriptors = AggregatorGeneratorHelpers.FlattenDescriptors(descriptorGroups);
        if (descriptors.Count == 0 || assemblyName is null || string.IsNullOrWhiteSpace(assemblyName))
        {
            return;
        }

        var aggregatorName = AggregatorNamePrefix + AssemblyNameSanitizer.SanitizeUnique(assemblyName);
        var source = ServiceProviderOperationEmitter.BuildAggregatorSource(
            aggregatorName,
            supportsAsyncScope,
            descriptors);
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

        var source = ServiceProviderOperationEmitter.BuildRootSource(
            assemblyName,
            localDescriptors,
            referencedAggregators);
        context.AddSource(GeneratedFileName, source);
    }

    private static EquatableArray<AggregatorMethod> FindReferencedAggregators(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var serviceProviderSymbol = compilation.GetTypeByMetadataName(ServiceProviderMetadataName);
        var cancellationTokenSymbol = compilation.GetTypeByMetadataName(CancellationTokenMetadataName);
        if (serviceProviderSymbol is null || cancellationTokenSymbol is null)
        {
            return EquatableArray<AggregatorMethod>.Empty;
        }

        return ReferencedAggregatorCache.GetOperationAggregators(
            compilation,
            (assembly, methods) =>
            {
                var expectedMetadataName =
                    $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.SanitizeUnique(assembly.Name)}";
                var aggregatorType = assembly.GetTypeByMetadataName(expectedMetadataName);
                if (aggregatorType is not null && HasAggregatorAttribute(aggregatorType))
                {
                    TryCollectAggregatorMethods(
                        aggregatorType,
                        compilation,
                        serviceProviderSymbol,
                        cancellationTokenSymbol,
                        methods);
                }
            },
            static assembly => ExtractCachedAssemblyAggregators(assembly),
            cancellationToken);
    }

    private static (ImmutableArray<AggregatorMethod> Methods, bool HasNonPublicContext) ExtractCachedAssemblyAggregators(
        IAssemblySymbol assembly)
    {
        var expectedMetadataName =
            $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.SanitizeUnique(assembly.Name)}";
        var aggregatorType = assembly.GetTypeByMetadataName(expectedMetadataName);
        if (aggregatorType is null || !HasAggregatorAttribute(aggregatorType))
        {
            return (ImmutableArray<AggregatorMethod>.Empty, false);
        }

        var methods = new List<AggregatorMethod>();
        if (!TryCollectAggregatorMethods(
                aggregatorType,
                compilation: null,
                serviceProviderSymbol: null,
                cancellationTokenSymbol: null,
                methods))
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
        INamedTypeSymbol? serviceProviderSymbol,
        INamedTypeSymbol? cancellationTokenSymbol,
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
                    Parameters.Length: 2 or 3
                } operationMethod ||
                !AggregatorGeneratorHelpers.TryGetPriority(operationMethod.Name, ExecuteMethodPrefix, out var priority))
            {
                continue;
            }

            var firstParam = operationMethod.Parameters[0].Type;
            var lastParam = operationMethod.Parameters[operationMethod.Parameters.Length - 1].Type;
            var matchesProvider = serviceProviderSymbol is not null
                ? SymbolEqualityComparer.Default.Equals(firstParam, serviceProviderSymbol)
                : ReferencedAggregatorCache.IsMetadataType(firstParam, "IServiceProvider", "System");
            var matchesCancellationToken = cancellationTokenSymbol is not null
                ? SymbolEqualityComparer.Default.Equals(lastParam, cancellationTokenSymbol)
                : ReferencedAggregatorCache.IsMetadataType(lastParam, "CancellationToken", "System.Threading");
            if (!matchesProvider || !matchesCancellationToken)
            {
                continue;
            }

            string? contextTypeName = null;
            if (operationMethod.Parameters.Length == 3)
            {
                var contextType = operationMethod.Parameters[1].Type;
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
                if (contextTypeName == CancellationTokenFullName)
                {
                    continue;
                }
            }

            methods.Add(new AggregatorMethod
            {
                AggregatorTypeName = aggregatorTypeName,
                MethodName = operationMethod.Name,
                ContextTypeName = contextTypeName,
                Priority = priority,
                SortKey = $"{aggregatorTypeName}.{operationMethod.Name}"
            });
        }

        return true;
    }

    private readonly record struct AssemblyOperationMeta
    {
        public required string? AssemblyName { get; init; }
        public required bool HasRootAttribute { get; init; }
        public required bool HasDisableDiscoveryAttribute { get; init; }
        public required bool SupportsAsyncScope { get; init; }
    }

    private readonly record struct AggregatorBuildInfo
    {
        public required string? AssemblyName { get; init; }
        public required bool SupportsAsyncScope { get; init; }
    }
}
