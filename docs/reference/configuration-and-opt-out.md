# Configuration & Opt-Out

`SharpServiceCollection` includes two independent incremental source generators (`InjectableDependencyGenerator` and `ServiceRegistrationGenerator`). You can configure or disable either one per assembly using assembly attributes (recommended) or MSBuild properties.

## Options Summary

| Goal | Assembly Attribute (Recommended) | MSBuild Property (`.csproj`) |
| --- | --- | --- |
| Enable root startup orchestration | `[assembly: ServiceRegistrationRoot]` | `<ServiceRegistrationRoot>true</ServiceRegistrationRoot>` |
| Disable attributed DI generation | `[assembly: DisableInjectableDependencyDiscovery]` | `<DisableInjectableDependencyDiscovery>true</DisableInjectableDependencyDiscovery>` |
| Disable `[ServiceRegistrationItem]` generation | `[assembly: DisableServiceRegistrationItemDiscovery]` | `<DisableServiceRegistrationItemDiscovery>true</DisableServiceRegistrationItemDiscovery>` |

## Examples

::: code-group

```csharp [AssemblyInfo.cs]
using SharpServiceCollection.Attributes;

// Host project enabling cross-project startup orchestration:
[assembly: ServiceRegistrationRoot]

// Optional: disable attributed DI generation in a project that uses reflection instead:
[assembly: DisableInjectableDependencyDiscovery]
```

```xml [MyProject.csproj]
<PropertyGroup>
    <ServiceRegistrationRoot>true</ServiceRegistrationRoot>
    <DisableInjectableDependencyDiscovery>true</DisableInjectableDependencyDiscovery>
    <DisableServiceRegistrationItemDiscovery>true</DisableServiceRegistrationItemDiscovery>
</PropertyGroup>
```

:::

Disabling `InjectableDependencyDiscovery` suppresses only generated `AddAttributedServices()` output. Runtime reflection APIs (`AddServicesFromAssembly(...)`) remain available.

## Large-Solution Performance (30k-40k Classes)

- Both generators use Roslyn's `ForAttributeWithMetadataName`, so the compiler only inspects classes actually carrying `[InjectableDependency]` or `[ServiceRegistrationItem]` rather than scanning all syntax trees.
- Pipeline outputs use value-equatable records (`EquatableArray<T>` and `readonly record struct`) so unrelated edits inside method bodies reuse cached outputs without regenerating files.
- `ServiceRegistrationGenerator` gates cross-assembly aggregator scanning strictly to `ServiceRegistrationRoot` projects, so non-root class libraries perform zero referenced-assembly scans on IDE edits.
- For pure domain/contract assemblies that contain zero DI services or registration items, adding `[assembly: DisableInjectableDependencyDiscovery]` and `[assembly: DisableServiceRegistrationItemDiscovery]` skips output emission completely.
