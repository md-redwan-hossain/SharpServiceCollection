using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Constants;
using SharpServiceCollection.Enums;
using SharpServiceCollection.InternalTypes;

namespace SharpServiceCollection.Generators;

[Generator]
public sealed class InjectableDependencyGenerator : IIncrementalGenerator
{
    private const string RuntimeAssemblyName = "SharpServiceCollection";
    private const string DisablePropertyName = "build_property.DisableInjectableDependencyDiscovery";
    private const string DisableDiscoveryAttributeName = nameof(DisableInjectableDependencyDiscoveryAttribute);
    private const string GeneratedFileName = "SharpServiceCollection.InjectableDependency.Generated.g.cs";
    private const string InterfaceNamePrefix = "I";

    private const string NonGenericAttributeMetadataName =
        "SharpServiceCollection.Attributes.InjectableDependencyAttribute";
    private const string GenericAttributeMetadataName =
        "SharpServiceCollection.Attributes.InjectableDependencyAttribute`1";

    private static readonly HashSet<string> IgnoredFrameworkInterfaces = new(StringComparer.Ordinal)
    {
        "System.IDisposable",
        "System.IAsyncDisposable",
        "System.ICloneable",
        "System.IComparable",
        "System.IComparable`1",
        "System.IEquatable`1",
        "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable",
        "System.Runtime.Serialization.ISerializable"
    };

    private static class TrackingNames
    {
        internal const string NonGeneric = "InjectableDependency.NonGeneric";
        internal const string Generic = "InjectableDependency.Generic";
        internal const string CollectNonGeneric = "InjectableDependency.CollectNonGeneric";
        internal const string CollectGeneric = "InjectableDependency.CollectGeneric";
        internal const string CombineStreams = "InjectableDependency.CombineStreams";
        internal const string CombineAssembly = "InjectableDependency.CombineAssembly";
    }

    private static class AttributeMetadata
    {
        internal const string Name = "InjectableDependencyAttribute";
        internal const string Namespace = "SharpServiceCollection.Attributes";
    }

    private static class AttributeProperties
    {
        internal const string TryAdd = nameof(InjectableDependencyAttribute.TryAdd);
        internal const string Enumerable = nameof(InjectableDependencyAttribute.Enumerable);
        internal const string Key = nameof(InjectableDependencyAttribute.Key);
        internal const string Priority = nameof(InjectableDependencyAttribute.Priority);
    }

    private static readonly DiagnosticDescriptor EnumerableRequiresTryAdd = new(
        id: DiagnosticIds.EnumerableRequiresTryAdd,
        title: "Enumerable registration requires TryAdd",
        messageFormat: "Enumerable=true requires TryAdd=true for '{0}'",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "When Enumerable is true, registrations must use TryAdd so duplicate implementations can coexist.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    private static readonly DiagnosticDescriptor MatchingInterfaceMissing = new(
        id: DiagnosticIds.MatchingInterfaceMissing,
        title: "Matching interface not found",
        messageFormat: "ResolveBy.MatchingInterface requires interface '{0}' on '{1}'",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "ResolveBy.MatchingInterface expects an interface named I{TypeName}.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    private static readonly DiagnosticDescriptor InvalidLifetime = new(
        id: DiagnosticIds.InvalidLifetime,
        title: "Unsupported InjectableDependency lifetime",
        messageFormat: "Unsupported lifetime '{0}' on '{1}'",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Lifetime must be Singleton, Scoped, or Transient.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    private static readonly DiagnosticDescriptor InvalidResolveBy = new(
        id: DiagnosticIds.InvalidResolveBy,
        title: "Unsupported InjectableDependency resolve strategy",
        messageFormat: "Unsupported resolve strategy on '{0}'",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "ResolveBy must be Self, ImplementedInterface, or MatchingInterface.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    private static readonly DiagnosticDescriptor ImplementationMustBeConcreteAndAccessible = new(
        id: DiagnosticIds.ImplementationMustBeConcreteAndAccessible,
        title: "InjectableDependency target must be concrete and accessible",
        messageFormat: "Type '{0}' cannot be registered because it is abstract, static, file-local, or not accessible from generated code",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Classes marked with [InjectableDependency] must be non-abstract, non-static, and public or internal.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    private static readonly DiagnosticDescriptor ServiceTypeNotAssignable = new(
        id: DiagnosticIds.ServiceTypeNotAssignable,
        title: "Implementation is not assignable to service type",
        messageFormat: "Type '{0}' does not implement or inherit '{1}'",
        category: SharedConsts.DiagnosticCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The class marked with [InjectableDependency<T>] must implement or inherit T.",
        helpLinkUri: string.Format(SharedConsts.HelpLinkUriFormat, SharedConsts.SourceGeneratedHelpAnchor));

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var isDisabled = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue(DisablePropertyName, out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

        var nonGenericStream = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NonGenericAttributeMetadataName,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => AnalyzeClass(ctx, ct))
            .WithTrackingName(TrackingNames.NonGeneric);

        var genericStream = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                GenericAttributeMetadataName,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => AnalyzeClass(ctx, ct))
            .WithTrackingName(TrackingNames.Generic);

        var compilationMeta = context.CompilationProvider
            .Select(static (compilation, _) => ExtractCompilationMeta(compilation));

        var combined = nonGenericStream
            .Collect()
            .Select(static (items, _) => new EquatableArray<TypeRegistrationResult>(items))
            .WithTrackingName(TrackingNames.CollectNonGeneric)
            .Combine(genericStream
                .Collect()
                .Select(static (items, _) => new EquatableArray<TypeRegistrationResult>(items))
                .WithTrackingName(TrackingNames.CollectGeneric))
            .WithTrackingName(TrackingNames.CombineStreams)
            .Combine(compilationMeta)
            .WithTrackingName(TrackingNames.CombineAssembly)
            .Combine(isDisabled);

        context.RegisterSourceOutput(combined,
            static (spc, source) =>
            {
                var meta = source.Left.Right;
                if (source.Right || meta.HasDisableDiscoveryAttribute)
                {
                    return;
                }

                EmitGeneratedCode(
                    spc,
                    source.Left.Left.Left,
                    source.Left.Left.Right,
                    meta.AssemblyName);
            });
    }

    private static CompilationMeta ExtractCompilationMeta(Compilation compilation)
    {
        var hasDisableDiscoveryAttribute = false;
        foreach (var attribute in compilation.Assembly.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is { Name: DisableDiscoveryAttributeName } &&
                attributeClass.ContainingNamespace.ToDisplayString() == AttributeMetadata.Namespace)
            {
                hasDisableDiscoveryAttribute = true;
                break;
            }
        }

        return new CompilationMeta
        {
            AssemblyName = compilation.AssemblyName,
            HasDisableDiscoveryAttribute = hasDisableDiscoveryAttribute
        };
    }

    private readonly record struct CompilationMeta
    {
        public required string? AssemblyName { get; init; }
        public required bool HasDisableDiscoveryAttribute { get; init; }
    }

    private static TypeRegistrationResult AnalyzeClass(
        GeneratorAttributeSyntaxContext ctx,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ctx.TargetSymbol is not INamedTypeSymbol symbol)
        {
            return new TypeRegistrationResult
            {
                Descriptors = EquatableArray<ServiceRegistrationDescriptor>.Empty,
                Diagnostics = EquatableArray<PendingDiagnostic>.Empty
            };
        }

        if (symbol.IsAbstract || symbol.IsStatic || !IsAccessibleFromGeneratedCode(symbol))
        {
            var location = SourceLocationInfo.From(
                symbol.Locations.Length == 0 ? null : symbol.Locations[0]);
            return new TypeRegistrationResult
            {
                Descriptors = EquatableArray<ServiceRegistrationDescriptor>.Empty,
                Diagnostics = new EquatableArray<PendingDiagnostic>(
                    ImmutableArray.Create(new PendingDiagnostic
                    {
                        DiagnosticId = DiagnosticIds.ImplementationMustBeConcreteAndAccessible,
                        Location = location,
                        Arg0 = symbol.ToDisplayString()
                    }))
            };
        }

        var registrations = new List<RegistrationModel>();
        var diagnostics = new List<PendingDiagnostic>();
        CollectRegistrations(ctx.Attributes, symbol, registrations, diagnostics, cancellationToken);

        var descriptors = ExpandRegistrations(registrations, diagnostics, cancellationToken);

        return new TypeRegistrationResult
        {
            Descriptors = new EquatableArray<ServiceRegistrationDescriptor>(
                ImmutableArray.CreateRange(descriptors)),
            Diagnostics = new EquatableArray<PendingDiagnostic>(
                ImmutableArray.CreateRange(diagnostics))
        };
    }

    private static bool IsAccessibleFromGeneratedCode(INamedTypeSymbol symbol)
    {
        if (symbol.IsFileLocal)
        {
            return false;
        }

        for (INamedTypeSymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    private static void EmitGeneratedCode(
        SourceProductionContext context,
        EquatableArray<TypeRegistrationResult> nonGenericResults,
        EquatableArray<TypeRegistrationResult> genericResults,
        string? assemblyName)
    {
        if (string.Equals(assemblyName, RuntimeAssemblyName, StringComparison.Ordinal))
        {
            return;
        }

        var rawDescriptors = new List<ServiceRegistrationDescriptor>();
        CollectRawDescriptors(nonGenericResults, rawDescriptors, context);
        CollectRawDescriptors(genericResults, rawDescriptors, context);

        rawDescriptors.Sort(static (a, b) =>
        {
            var cmp = b.Priority.CompareTo(a.Priority);
            return cmp != 0
                ? cmp
                : StringComparer.Ordinal.Compare(a.ImplementationNameSortKey, b.ImplementationNameSortKey);
        });

        var deduped = new List<ServiceRegistrationDescriptor>(rawDescriptors.Count);
        var seen = new HashSet<(string ServiceTypeName, string ImplementationTypeName, string Key,
            InstanceLifetime Lifetime, bool TryAdd, bool Enumerable)>();

        foreach (var descriptor in rawDescriptors)
        {
            var key = (descriptor.ServiceTypeName, descriptor.ImplementationTypeName, descriptor.Key,
                descriptor.Lifetime, descriptor.TryAdd, descriptor.Enumerable);
            if (seen.Add(key))
            {
                deduped.Add(descriptor);
            }
        }

        var generatedSource = InjectableDependencyEmitter.BuildSource(deduped, assemblyName);
        context.AddSource(GeneratedFileName, SourceText.From(generatedSource, Encoding.UTF8));
    }

    private static void CollectRawDescriptors(
        EquatableArray<TypeRegistrationResult> results,
        List<ServiceRegistrationDescriptor> descriptors,
        SourceProductionContext context)
    {
        foreach (var result in results)
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                ReportPendingDiagnostic(context, diagnostic);
            }

            foreach (var descriptor in result.Descriptors)
            {
                descriptors.Add(descriptor);
            }
        }
    }

    private static void ReportPendingDiagnostic(
        SourceProductionContext context,
        PendingDiagnostic diagnostic)
    {
        var location = diagnostic.Location?.ToLocation();
        switch (diagnostic.DiagnosticId)
        {
            case DiagnosticIds.EnumerableRequiresTryAdd:
                context.ReportDiagnostic(Diagnostic.Create(EnumerableRequiresTryAdd, location, diagnostic.Arg0));
                break;
            case DiagnosticIds.MatchingInterfaceMissing:
                context.ReportDiagnostic(Diagnostic.Create(MatchingInterfaceMissing, location, diagnostic.Arg0, diagnostic.Arg1));
                break;
            case DiagnosticIds.InvalidLifetime:
                context.ReportDiagnostic(Diagnostic.Create(InvalidLifetime, location, diagnostic.Arg0, diagnostic.Arg1));
                break;
            case DiagnosticIds.InvalidResolveBy:
                context.ReportDiagnostic(Diagnostic.Create(InvalidResolveBy, location, diagnostic.Arg0));
                break;
            case DiagnosticIds.ImplementationMustBeConcreteAndAccessible:
                context.ReportDiagnostic(Diagnostic.Create(ImplementationMustBeConcreteAndAccessible, location, diagnostic.Arg0));
                break;
            case DiagnosticIds.ServiceTypeNotAssignable:
                context.ReportDiagnostic(Diagnostic.Create(ServiceTypeNotAssignable, location, diagnostic.Arg0, diagnostic.Arg1));
                break;
        }
    }

    private static void CollectRegistrations(
        ImmutableArray<AttributeData> attributes,
        INamedTypeSymbol typeSymbol,
        ICollection<RegistrationModel> registrations,
        ICollection<PendingDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        foreach (var attribute in attributes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is null)
            {
                continue;
            }

            if (IsNonGenericInjectableDependencyAttribute(attributeClass))
            {
                var registration = CreateNonGenericRegistration(typeSymbol, attribute, diagnostics);
                if (registration is not null)
                {
                    registrations.Add(registration.Value);
                }
            }
            else if (IsGenericInjectableDependencyAttribute(attributeClass))
            {
                var registration = CreateGenericRegistration(typeSymbol, attribute, diagnostics);
                if (registration is not null)
                {
                    registrations.Add(registration.Value);
                }
            }
        }
    }

    private static bool IsNonGenericInjectableDependencyAttribute(INamedTypeSymbol attributeClass) =>
        attributeClass is { IsGenericType: false, Name: AttributeMetadata.Name }
        && attributeClass.ContainingNamespace.ToDisplayString() == AttributeMetadata.Namespace;

    private static bool IsGenericInjectableDependencyAttribute(INamedTypeSymbol attributeClass) =>
        attributeClass is { IsGenericType: true, ConstructedFrom.Name: AttributeMetadata.Name }
        && attributeClass.ConstructedFrom.ContainingNamespace.ToDisplayString() == AttributeMetadata.Namespace;

    private static RegistrationModel? CreateNonGenericRegistration(
        INamedTypeSymbol implementationType,
        AttributeData attribute,
        ICollection<PendingDiagnostic> diagnostics)
    {
        if (attribute.ConstructorArguments.Length != 2)
        {
            return null;
        }

        if (!TryParseLifetime(attribute.ConstructorArguments[0], out var lifetime))
        {
            diagnostics.Add(new PendingDiagnostic
            {
                DiagnosticId = DiagnosticIds.InvalidLifetime,
                Location = SourceLocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()),
                Arg0 = attribute.ConstructorArguments[0].Value?.ToString() ?? "null",
                Arg1 = implementationType.ToDisplayString()
            });
            return null;
        }

        if (!TryParseResolveBy(attribute.ConstructorArguments[1], out var resolveBy))
        {
            diagnostics.Add(new PendingDiagnostic
            {
                DiagnosticId = DiagnosticIds.InvalidResolveBy,
                Location = SourceLocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()),
                Arg0 = implementationType.ToDisplayString()
            });
            return null;
        }

        return new RegistrationModel
        {
            ImplementationType = implementationType,
            ExplicitServiceType = null,
            ResolveBy = resolveBy,
            Lifetime = lifetime,
            TryAdd = GetNamedBool(attribute, AttributeProperties.TryAdd, defaultValue: true),
            Enumerable = GetNamedBool(attribute, AttributeProperties.Enumerable, defaultValue: false),
            Key = GetNamedString(attribute, AttributeProperties.Key),
            Priority = GetNamedInt(attribute, AttributeProperties.Priority, defaultValue: 0),
            Location = attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()
        };
    }

    private static RegistrationModel? CreateGenericRegistration(
        INamedTypeSymbol implementationType,
        AttributeData attribute,
        ICollection<PendingDiagnostic> diagnostics)
    {
        if (attribute.ConstructorArguments.Length != 1)
        {
            return null;
        }

        if (!TryParseLifetime(attribute.ConstructorArguments[0], out var lifetime))
        {
            diagnostics.Add(new PendingDiagnostic
            {
                DiagnosticId = DiagnosticIds.InvalidLifetime,
                Location = SourceLocationInfo.From(attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()),
                Arg0 = attribute.ConstructorArguments[0].Value?.ToString() ?? "null",
                Arg1 = implementationType.ToDisplayString()
            });
            return null;
        }

        var attributeClass = attribute.AttributeClass;
        if (attributeClass?.TypeArguments.Length != 1 ||
            attributeClass.TypeArguments[0] is not INamedTypeSymbol explicitServiceType)
        {
            return null;
        }

        return new RegistrationModel
        {
            ImplementationType = implementationType,
            ExplicitServiceType = explicitServiceType,
            ResolveBy = default,
            Lifetime = lifetime,
            TryAdd = GetNamedBool(attribute, AttributeProperties.TryAdd, defaultValue: true),
            Enumerable = GetNamedBool(attribute, AttributeProperties.Enumerable, defaultValue: false),
            Key = GetNamedString(attribute, AttributeProperties.Key),
            Priority = GetNamedInt(attribute, AttributeProperties.Priority, defaultValue: 0),
            Location = attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()
        };
    }

    private static bool TryParseLifetime(TypedConstant value, out InstanceLifetime lifetime)
    {
        lifetime = default;
        if (value.Value is not byte numeric ||
            numeric is not ((byte)InstanceLifetime.Singleton or
                (byte)InstanceLifetime.Scoped or
                (byte)InstanceLifetime.Transient))
        {
            return false;
        }

        lifetime = (InstanceLifetime)numeric;
        return true;
    }

    private static bool TryParseResolveBy(TypedConstant value, out ResolveBy resolveBy)
    {
        resolveBy = default;
        if (value.Value is not byte numeric ||
            numeric is not ((byte)ResolveBy.Self or
                (byte)ResolveBy.ImplementedInterface or
                (byte)ResolveBy.MatchingInterface))
        {
            return false;
        }

        resolveBy = (ResolveBy)numeric;
        return true;
    }

    private static bool GetNamedBool(AttributeData attribute, string key, bool defaultValue)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == key && argument.Value.Value is bool boolValue)
            {
                return boolValue;
            }
        }

        return defaultValue;
    }

    private static string GetNamedString(AttributeData attribute, string key)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == key && argument.Value.Value is string stringValue)
            {
                return stringValue;
            }
        }

        return string.Empty;
    }

    private static int GetNamedInt(AttributeData attribute, string key, int defaultValue)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key != key)
            {
                continue;
            }

            return argument.Value.Value switch
            {
                int intValue => intValue,
                uint uintValue when uintValue <= int.MaxValue => (int)uintValue,
                _ => defaultValue
            };
        }

        return defaultValue;
    }

    private static IReadOnlyList<ServiceRegistrationDescriptor> ExpandRegistrations(
        IReadOnlyCollection<RegistrationModel> registrations,
        ICollection<PendingDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var output = new List<ServiceRegistrationDescriptor>();

        foreach (var registration in registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (registration is { TryAdd: false, Enumerable: true })
            {
                diagnostics.Add(new PendingDiagnostic
                {
                    DiagnosticId = DiagnosticIds.EnumerableRequiresTryAdd,
                    Location = SourceLocationInfo.From(registration.Location),
                    Arg0 = registration.ImplementationType.ToDisplayString()
                });
                continue;
            }

            if (registration.ExplicitServiceType is not null)
            {
                if (!IsAssignableTo(registration.ImplementationType, registration.ExplicitServiceType))
                {
                    diagnostics.Add(new PendingDiagnostic
                    {
                        DiagnosticId = DiagnosticIds.ServiceTypeNotAssignable,
                        Location = SourceLocationInfo.From(registration.Location),
                        Arg0 = registration.ImplementationType.ToDisplayString(),
                        Arg1 = registration.ExplicitServiceType.ToDisplayString()
                    });
                    continue;
                }

                output.Add(ToDescriptor(registration.ExplicitServiceType, registration.ImplementationType, registration));
                continue;
            }

            var isOpenGeneric = registration.ImplementationType.IsGenericType &&
                                registration.ImplementationType.TypeParameters.Length > 0;

            switch (registration.ResolveBy)
            {
                case ResolveBy.Self:
                    output.Add(ToDescriptor(
                        registration.ImplementationType,
                        registration.ImplementationType,
                        registration));
                    break;

                case ResolveBy.MatchingInterface:
                {
                    var interfaceName = $"{InterfaceNamePrefix}{registration.ImplementationType.Name}";
                    var matched = registration.ImplementationType.AllInterfaces
                        .FirstOrDefault(i => i.Name == interfaceName &&
                            (!isOpenGeneric || i.TypeParameters.Length == registration.ImplementationType.TypeParameters.Length));
                    if (matched is null)
                    {
                        diagnostics.Add(new PendingDiagnostic
                        {
                            DiagnosticId = DiagnosticIds.MatchingInterfaceMissing,
                            Location = SourceLocationInfo.From(registration.Location),
                            Arg0 = interfaceName,
                            Arg1 = registration.ImplementationType.ToDisplayString()
                        });
                        continue;
                    }

                    output.Add(ToDescriptor(matched, registration.ImplementationType, registration));
                    break;
                }

                case ResolveBy.ImplementedInterface:
                    foreach (var interfaceType in registration.ImplementationType.AllInterfaces)
                    {
                        if (IsIgnoredFrameworkInterface(interfaceType))
                        {
                            continue;
                        }

                        if (isOpenGeneric &&
                            interfaceType.TypeParameters.Length != registration.ImplementationType.TypeParameters.Length)
                        {
                            continue;
                        }

                        output.Add(ToDescriptor(interfaceType, registration.ImplementationType, registration));
                    }

                    break;

                default:
                    diagnostics.Add(new PendingDiagnostic
                    {
                        DiagnosticId = DiagnosticIds.InvalidResolveBy,
                        Location = SourceLocationInfo.From(registration.Location),
                        Arg0 = registration.ImplementationType.ToDisplayString()
                    });
                    break;
            }
        }

        return output;
    }

    private static bool IsAssignableTo(INamedTypeSymbol implType, INamedTypeSymbol serviceType)
    {
        if (SymbolEqualityComparer.Default.Equals(implType, serviceType))
        {
            return true;
        }

        foreach (var iface in implType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iface, serviceType))
            {
                return true;
            }
        }

        for (var current = implType.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, serviceType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIgnoredFrameworkInterface(INamedTypeSymbol interfaceType)
    {
        var original = interfaceType.OriginalDefinition;
        var metadataName = original.ContainingNamespace.IsGlobalNamespace
            ? original.MetadataName
            : $"{original.ContainingNamespace.ToDisplayString()}.{original.MetadataName}";
        return IgnoredFrameworkInterfaces.Contains(metadataName);
    }

    private static string FormatTypeForTypeOf(INamedTypeSymbol type, bool asOpenGeneric)
    {
        if (asOpenGeneric && type.IsGenericType)
        {
            return type.ConstructUnboundGenericType().ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        return type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    private static ServiceRegistrationDescriptor ToDescriptor(
        INamedTypeSymbol serviceType,
        INamedTypeSymbol implementationType,
        RegistrationModel registration)
    {
        var isOpenGeneric = implementationType.IsGenericType && implementationType.TypeParameters.Length > 0;
        var implTypeName = FormatTypeForTypeOf(implementationType, isOpenGeneric);
        var serviceTypeName = FormatTypeForTypeOf(serviceType, isOpenGeneric);

        return new ServiceRegistrationDescriptor
        {
            ServiceTypeName = serviceTypeName,
            ImplementationTypeName = implTypeName,
            Lifetime = registration.Lifetime,
            TryAdd = registration.TryAdd,
            Enumerable = registration.Enumerable,
            Key = registration.Key,
            Priority = registration.Priority,
            ImplementationNameSortKey = implTypeName
        };
    }
}
