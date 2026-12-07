# Configuration & Opt-Out

`SharpServiceCollection` includes three independent incremental source generators (`InjectableDependencyGenerator`, `ServiceRegistrationGenerator`, and `ServiceProviderOperationGenerator`). You can configure or disable any of them per assembly using assembly attributes (recommended) or MSBuild properties.

## Options Summary

| Goal | Assembly Attribute (Recommended) | MSBuild Property (`.csproj`) |
| --- | --- | --- |
| Enable service registration root | `[assembly: ServiceRegistrationRoot]` | `<ServiceRegistrationRoot>true</ServiceRegistrationRoot>` |
| Enable service provider operation root | `[assembly: ServiceProviderOperationRoot]` | `<ServiceProviderOperationRoot>true</ServiceProviderOperationRoot>` |
| Disable attributed DI generation | `[assembly: DisableInjectableDependencyDiscovery]` | `<DisableInjectableDependencyDiscovery>true</DisableInjectableDependencyDiscovery>` |
| Disable `[ServiceRegistrationItem]` generation | `[assembly: DisableServiceRegistrationItemDiscovery]` | `<DisableServiceRegistrationItemDiscovery>true</DisableServiceRegistrationItemDiscovery>` |
| Disable `[ServiceProviderOperationItem]` generation | `[assembly: DisableServiceProviderOperationItemDiscovery]` | `<DisableServiceProviderOperationItemDiscovery>true</DisableServiceProviderOperationItemDiscovery>` |

## Examples

::: code-group

```csharp [AssemblyInfo.cs]
using SharpServiceCollection.Attributes;

// Host project enabling cross-project startup orchestration:
[assembly: ServiceRegistrationRoot]
[assembly: ServiceProviderOperationRoot]

// Optional: disable unused generators in a pure domain/contracts assembly:
// [assembly: DisableInjectableDependencyDiscovery]
// [assembly: DisableServiceRegistrationItemDiscovery]
// [assembly: DisableServiceProviderOperationItemDiscovery]
```

```xml [MyProject.csproj]
<PropertyGroup>
    <!-- Host project opt-in -->
    <ServiceRegistrationRoot>true</ServiceRegistrationRoot>
    <ServiceProviderOperationRoot>true</ServiceProviderOperationRoot>

    <!-- Optional opt-outs for pure domain/contract projects -->
    <!-- <DisableInjectableDependencyDiscovery>true</DisableInjectableDependencyDiscovery> -->
    <!-- <DisableServiceRegistrationItemDiscovery>true</DisableServiceRegistrationItemDiscovery> -->
    <!-- <DisableServiceProviderOperationItemDiscovery>true</DisableServiceProviderOperationItemDiscovery> -->
</PropertyGroup>
```

:::

Disabling `InjectableDependencyDiscovery` suppresses only generated `AddAttributedServices()` output. Runtime reflection APIs (`AddServicesFromAssembly(...)`) remain available.

## Large-Solution Performance (30k-40k Classes)

- All three generators use Roslyn's `ForAttributeWithMetadataName`, so the compiler only inspects classes and records actually carrying `[InjectableDependency]`, `[ServiceRegistrationItem]`, or `[ServiceProviderOperationItem]` rather than scanning all syntax trees.
- Pipeline outputs use value-equatable records (`EquatableArray<T>` and `readonly record struct`) and strip diagnostics before `.Collect()` so unrelated edits and whitespace changes reuse cached outputs without regenerating files.
- `ServiceRegistrationGenerator` and `ServiceProviderOperationGenerator` gate cross-assembly aggregator scanning strictly to `ServiceRegistrationRoot` / `ServiceProviderOperationRoot` projects (and skip `System.*` / `Microsoft.*` framework assemblies), so non-root class libraries perform zero referenced-assembly scans on IDE edits.
- For pure domain/contract assemblies that contain zero DI services, registrations, or post-build operations, adding `[assembly: DisableInjectableDependencyDiscovery]`, `[assembly: DisableServiceRegistrationItemDiscovery]`, and `[assembly: DisableServiceProviderOperationItemDiscovery]` skips output emission completely.
