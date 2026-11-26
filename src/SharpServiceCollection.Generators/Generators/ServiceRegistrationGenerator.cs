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
    private const string DisablePropertyName = "build_property.DisableServiceRegistrationGenerator";
    private const string AttributesNamespaceName = "Attributes";
    private const string InterfacesNamespaceName = "Interfaces";
    private const string GeneratedSubnamespaceName = "Generated";

    private const string InterfaceName = nameof(IServiceRegistration);
    private const string AttributeName = nameof(ServiceRegistrationItemAttribute);
    private const string AttributeMetadataName = $"{LibraryNamespaceName}.{AttributesNamespaceName}.{AttributeName}";
    private const string RootAttributeMetadataName = $"{LibraryNamespaceName}.{AttributesNamespaceName}.{nameof(ServiceRegistrationRootAttribute)}";
    private const string DisableAttributeMetadataName = $"{LibraryNamespaceName}.{AttributesNamespaceName}.{nameof(DisableServiceRegistrationItemDiscoveryAttribute)}";

    private const string GeneratedFileName = "SharpServiceCollection.ServiceRegistration.g.cs";
    private const string AggregatorGeneratedFileName = "SharpServiceCollection.ServiceRegistration.Aggregator.g.cs";
    private const string PriorityPropertyName = "Priority";
    private const string RootPropertyName = "ServiceRegistrationRoot";
    private const string RegisterMethodName = "RegisterAsync";
    private const string ServiceCollectionMetadataName = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string CancellationTokenMetadataName = "global::System.Threading.CancellationToken";
    private const string GeneratedNamespace = $"{LibraryNamespaceName}.{GeneratedSubnamespaceName}";
    private const string AggregatorNamePrefix = "ServiceRegistrationAggregator_";

    private sealed record CompilationRegistrationMeta
    {
        public required string? AssemblyName { get; init; }
        public required bool HasRootAttribute { get; init; }
        public required bool HasDisableAttribute { get; init; }
        public required EquatableArray<AggregatorMethod> ReferencedAggregators { get; init; }
    }

    private static readonly DiagnosticDescriptor MustBeSealed = new(
        id: DiagnosticIds.ServiceRegistrationMustBeSealed,
        title: "Annotated class is not sealed",
        messageFormat: "Type '{0}' is decorated with [ServiceRegistrationItem] but is not sealed",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceRegistrationItem] must be sealed.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, "service-registration"));

    private static readonly DiagnosticDescriptor MustImplementInterface = new(
        id: DiagnosticIds.ServiceRegistrationMustImplementInterface,
        title: "Missing implementation of IServiceRegistration",
        messageFormat: "Type '{0}' must implement IServiceRegistration or IServiceRegistration<TContext>",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Types annotated with [ServiceRegistrationItem] must implement IServiceRegistration or IServiceRegistration<TContext>.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, "service-registration"));

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var isDisabledProp = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue(DisablePropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var isRootProp = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue("build_property." + RootPropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var analyzedCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeMetadataName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, _) => AnalyzeClass(ctx))
            .Collect()
            .Select(static (arr, _) => new EquatableArray<RegistrationAnalysis>(arr));

        var compilationMeta = context.CompilationProvider
            .Combine(isRootProp)
            .Combine(isDisabledProp)
            .Select(static (input, ct) => ExtractCompilationMeta(input.Left.Left, input.Left.Right, input.Right, ct));

        var pipeline = compilationMeta
            .Combine(analyzedCandidates)
            .Combine(isRootProp)
            .Combine(isDisabledProp);

        context.RegisterSourceOutput(pipeline, static (spc, input) =>
        {
            var meta = input.Left.Left.Left;
            var analyses = input.Left.Left.Right;
            var effectiveRoot = input.Left.Right || meta.HasRootAttribute;
            var effectiveDisabled = input.Right || meta.HasDisableAttribute;

            if (effectiveDisabled)
            {
                return;
            }

            foreach (var analysis in analyses)
            {
                ReportDiagnostics(spc, analysis);
            }

            var descriptors = GetDescriptors(analyses);
            if (descriptors.Count > 0 && !string.IsNullOrWhiteSpace(meta.AssemblyName))
            {
                var aggregatorName = AggregatorNamePrefix + AssemblyNameSanitizer.SanitizeIdentifier(meta.AssemblyName!);
                spc.AddSource(AggregatorGeneratedFileName, ServiceRegistrationEmitter.BuildAggregatorSource(aggregatorName, descriptors));
            }

            if (effectiveRoot && (descriptors.Count > 0 || !meta.ReferencedAggregators.IsEmpty))
            {
                spc.AddSource(
                    GeneratedFileName,
                    ServiceRegistrationEmitter.BuildRootSource(meta.AssemblyName, descriptors, meta.ReferencedAggregators));
            }
        });
    }

    private static CompilationRegistrationMeta ExtractCompilationMeta(
        Compilation compilation,
        bool isRootProp,
        bool isDisabledProp,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hasDisable = isDisabledProp || HasAssemblyAttribute(compilation, DisableAttributeMetadataName);
        var hasRoot = isRootProp || HasAssemblyAttribute(compilation, RootAttributeMetadataName);

        if (hasDisable || !hasRoot)
        {
            return new CompilationRegistrationMeta
            {
                AssemblyName = compilation.AssemblyName,
                HasRootAttribute = hasRoot,
                HasDisableAttribute = hasDisable,
                ReferencedAggregators = EquatableArray<AggregatorMethod>.Empty
            };
        }

        var aggregators = ImmutableArray.CreateBuilder<AggregatorMethod>();
        var visitedAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visitedAssemblies.Add(assembly))
            {
                continue;
            }

            // O(1) direct metadata lookup instead of recursively walking GlobalNamespace
            var aggregatorMetadataName =
                $"{GeneratedNamespace}.{AggregatorNamePrefix}{AssemblyNameSanitizer.SanitizeIdentifier(assembly.Name)}";
            var aggregatorType = assembly.GetTypeByMetadataName(aggregatorMetadataName);
            if (aggregatorType is not null)
            {
                AddAggregatorMethods(aggregatorType, aggregators);
            }
        }

        return new CompilationRegistrationMeta
        {
            AssemblyName = compilation.AssemblyName,
            HasRootAttribute = hasRoot,
            HasDisableAttribute = false,
            ReferencedAggregators = new EquatableArray<AggregatorMethod>(aggregators.ToImmutable())
        };
    }

    private static RegistrationAnalysis AnalyzeClass(GeneratorAttributeSyntaxContext context)
    {
        if (context.TargetSymbol is not INamedTypeSymbol classSymbol)
        {
            return default;
        }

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
            var location = SourceLocationInfo.From(classSymbol.Locations.Length == 0 ? null : classSymbol.Locations[0]);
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
            if (attribute.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != $"global::{AttributeMetadataName}")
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

    private static void ReportDiagnostics(SourceProductionContext context, RegistrationAnalysis analysis)
    {
        foreach (var diag in analysis.Diagnostics)
        {
            var descriptor = diag.DiagnosticId switch
            {
                DiagnosticIds.ServiceRegistrationMustBeSealed => MustBeSealed,
                DiagnosticIds.ServiceRegistrationMustImplementInterface => MustImplementInterface,
                _ => null
            };

            if (descriptor is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(descriptor, diag.Location?.ToLocation() ?? Location.None, diag.Arg0));
            }
        }
    }

    private static List<RegistrationDescriptor> GetDescriptors(EquatableArray<RegistrationAnalysis> analyses)
    {
        var descriptors = new List<RegistrationDescriptor>();
        foreach (var analysis in analyses)
        {
            if (!analysis.HasDescriptors)
            {
                continue;
            }

            foreach (var descriptor in analysis.Descriptors)
            {
                descriptors.Add(descriptor);
            }
        }

        descriptors.Sort(ServiceRegistrationEmitter.CompareDescriptors);
        return descriptors;
    }

    private static void AddAggregatorMethods(INamedTypeSymbol aggregator, ImmutableArray<AggregatorMethod>.Builder methods)
    {
        var aggregatorTypeName = aggregator.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        foreach (var member in aggregator.GetMembers())
        {
            if (member is not IMethodSymbol { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Parameters.Length: >= 1 and <= 3 } registrationMethod ||
                !TryGetPriority(registrationMethod.Name, out var priority) ||
                registrationMethod.Parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != ServiceCollectionMetadataName)
            {
                continue;
            }

            string? contextTypeName = null;
            if (registrationMethod.Parameters.Length == 2)
            {
                var p1Type = registrationMethod.Parameters[1].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (p1Type != CancellationTokenMetadataName)
                {
                    contextTypeName = p1Type;
                }
            }
            else if (registrationMethod.Parameters.Length == 3)
            {
                var p2Type = registrationMethod.Parameters[2].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (p2Type != CancellationTokenMetadataName)
                {
                    continue;
                }

                contextTypeName = registrationMethod.Parameters[1].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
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

    private static bool HasAssemblyAttribute(Compilation compilation, string attributeMetadataName)
    {
        var attrType = compilation.GetTypeByMetadataName(attributeMetadataName);
        if (attrType is null)
        {
            return false;
        }

        foreach (var attr in compilation.Assembly.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attrType))
            {
                return true;
            }
        }

        return false;
    }
}
