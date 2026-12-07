---
name: sharp-service-collection
description: >-
  Register .NET services into IServiceCollection at compile time or via reflection using
  SharpServiceCollection's [InjectableDependency] attributes, modular
  [ServiceRegistrationItem] / IServiceRegistration startup orchestration, and post-build
  [ServiceProviderOperationItem] / IServiceProviderOperation execution.
---

# SharpServiceCollection

Single NuGet package (`dotnet add package SharpServiceCollection`) bundling runtime extensions, attributes/interfaces, Roslyn source generators, and IDE code fixes.

Required namespaces:
- Attributes: `using SharpServiceCollection.Attributes;`
- Lifetimes & targets: `using SharpServiceCollection.Enums;`
- Registration contracts: `using SharpServiceCollection.Interfaces;`
- Generated extensions: `using SharpServiceCollection.Generated;`
- Reflection extensions: `using SharpServiceCollection.Extensions;`

## Attributed DI (`[InjectableDependency]`)

Decorate concrete, accessible (`public` or `internal`, non-abstract, non-static, non-file-local) service classes:

```csharp
// 1. Concrete class (ResolveBy.Self)
[InjectableDependency(InstanceLifetime.Transient, ResolveBy.Self)]
public sealed class TokenGenerator { }

// 2. Convention interface I{ClassName} (ResolveBy.MatchingInterface, checks AllInterfaces)
[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class OrderService : IOrderService { }

// 3. All implemented interfaces (ResolveBy.ImplementedInterface; excludes IDisposable, IAsyncDisposable, IEquatable<T>, etc.)
[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
public sealed class PaymentService : ICardPayment, IRefunds { }

// 4. Explicit service type (must implement or inherit T)
[InjectableDependency<IMessageHandler>(InstanceLifetime.Singleton)]
public sealed class WelcomeMessageHandler : IMessageHandler { }

// 5. Open generics (emits typeof(IRepository<>), typeof(Repository<>))
[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class Repository<T> : IRepository<T> { }
```

Named options (shared via `InjectableDependencyAttributeBase`):
- `TryAdd` (`bool`, default `true`): `true` uses `TryAdd*`; `false` uses `Add*`.
- `Key` (`string`, default `""`): registers a keyed service (`TryAddKeyed*`, `AddKeyed*`, or `TryAddEnumerable(ServiceDescriptor.DescribeKeyed(...))` when `Enumerable = true`).
- `Enumerable` (`bool`, default `false`): registers via `TryAddEnumerable` for `IEnumerable<T>` / `GetKeyedServices<T>(key)`. **Requires `TryAdd = true`** (`SSC001`).
- `Priority` (`int`, default `0`): higher runs first; negative runs after `0`. Ties sort deterministically by full type name (`StringComparer.Ordinal`).

Invoke generated registration methods:
```csharp
// Current assembly (internal extension):
services.AddAttributedServices();

// Referenced assembly named My.Module.Application (public extension):
services.AddAttributedServicesFrom_My_Module_Application();
```

Reflection alternative (for runtime plugins):
```csharp
services.AddServicesFromCurrentAssembly();
services.AddServicesFromAssembly(pluginAssembly);
services.AddServicesFromAssemblyContaining<PluginMarker>();
services.AddServicesFromAssemblyContaining(typeof(PluginMarker));
```

## Modular Startup Orchestration (`[ServiceRegistrationItem]`)

Use `[ServiceRegistrationItem]` for multi-file and multi-project DI wiring:

```csharp
// Contextless registration
[ServiceRegistrationItem(Priority = 10)]
public sealed class OrdersRegistration : IServiceRegistration
{
    public Task RegisterAsync(IServiceCollection services)
    {
        services.AddAttributedServices();
        return Task.CompletedTask;
    }
}

// Context-aware registration
[ServiceRegistrationItem(Priority = 20)]
public sealed class DatabaseRegistration : IServiceRegistration<AppStartupContext>
{
    public Task RegisterAsync(IServiceCollection services, AppStartupContext context)
    {
        services.AddSingleton(context.Configuration);
        return Task.CompletedTask;
    }
}
```

**Important contract rules:**
- `IServiceRegistration.RegisterAsync(IServiceCollection services)` and `IServiceRegistration<TContext>.RegisterAsync(IServiceCollection services, TContext context)` have **no `CancellationToken` parameter**. Never add one.
- Classes marked with `[ServiceRegistrationItem]` must be `sealed`, non-generic, accessible (`public` or `internal`), implement `IServiceRegistration` or `IServiceRegistration<TContext>`, and have an accessible parameterless constructor. Explicit interface implementation is supported.
- Higher `Priority` runs first (negative values run after `0`).

Enable the host project and run all discovered registrations (host + referenced projects):
```csharp
// In host AssemblyInfo.cs (recommended) or <ServiceRegistrationRoot>true</ServiceRegistrationRoot> in .csproj:
[assembly: ServiceRegistrationRoot]

// In Program.cs:
await builder.Services.AddServiceRegistrationItemsAsync();
await builder.Services.AddServiceRegistrationItemsAsync(appStartupContext);
```

## Post-Build Operations (`[ServiceProviderOperationItem]`)

Use `[ServiceProviderOperationItem]` with `IServiceProviderOperation` or `IServiceProviderOperation<TContext>` for post-`Build()` work against the built `IServiceProvider` (migrations, seeding, storage setup). Each operation runs in its own `CreateAsyncScope()` (or `CreateScope()` fallback).

```csharp
[ServiceProviderOperationItem(Priority = 200)]
public sealed class MigrationOperation : IServiceProviderOperation<DbSetupContext>
{
    public async Task ExecuteAsync(
        IServiceProvider serviceProvider,
        DbSetupContext context,
        CancellationToken cancellationToken = default)
    {
        var migrator = serviceProvider.GetRequiredService<IDbMigrator>();
        await migrator.MigrateAsync(dryRun: context.DryRun, cancellationToken: cancellationToken);
    }
}
```

Enable root generation in the startup project (strictly separate from `ServiceRegistrationRoot`):
```csharp
// In host AssemblyInfo.cs or <ServiceProviderOperationRoot>true</ServiceProviderOperationRoot> in .csproj:
[assembly: ServiceProviderOperationRoot]

// In Program.cs (after Build()):
await host.Services.ExecuteServiceProviderOperationsAsync(cancellationToken);
await host.Services.ExecuteServiceProviderOperationsAsync(dbSetupContext, cancellationToken);
```

**Important post-build rules:**
- Classes/records marked with `[ServiceProviderOperationItem]` must be `sealed` (`SSC010`), implement `IServiceProviderOperation` or `IServiceProviderOperation<TContext>` (`SSC011`), be non-generic and `public`/`internal` with an accessible parameterless (or all-optional) constructor and no unsatisfied `required` members (`SSC012`).
- `TContext` must be `public` and cannot be `CancellationToken` (`SSC013`).
- Generated `ExecuteServiceProviderOperationsAsync` throws `ArgumentNullException` if `serviceProvider` is `null`, checks `cancellationToken.ThrowIfCancellationRequested()` before each operation, and wraps each operation in its own `CreateAsyncScope()` (or `CreateScope()` fallback).

## Opt-Out & Configuration

| Goal | Assembly Attribute (Recommended) | MSBuild Property |
| --- | --- | --- |
| Enable service registration root | `[assembly: ServiceRegistrationRoot]` | `<ServiceRegistrationRoot>true</ServiceRegistrationRoot>` |
| Enable service provider operation root | `[assembly: ServiceProviderOperationRoot]` | `<ServiceProviderOperationRoot>true</ServiceProviderOperationRoot>` |
| Disable attributed DI generation | `[assembly: DisableInjectableDependencyDiscovery]` | `<DisableInjectableDependencyDiscovery>true</DisableInjectableDependencyDiscovery>` |
| Disable `[ServiceRegistrationItem]` generation | `[assembly: DisableServiceRegistrationItemDiscovery]` | `<DisableServiceRegistrationItemDiscovery>true</DisableServiceRegistrationItemDiscovery>` |
| Disable `[ServiceProviderOperationItem]` generation | `[assembly: DisableServiceProviderOperationItemDiscovery]` | `<DisableServiceProviderOperationItemDiscovery>true</DisableServiceProviderOperationItemDiscovery>` |

## Diagnostics (`SSC001`-`SSC013`)

| ID | Meaning |
| --- | --- |
| `SSC001` | `Enumerable = true` requires `TryAdd = true` |
| `SSC002` | `ResolveBy.MatchingInterface` requires an `I{ClassName}` interface |
| `SSC003` | Invalid `InstanceLifetime` value |
| `SSC004` | Invalid `ResolveBy` value |
| `SSC005` | `[ServiceRegistrationItem]` class must be `sealed` |
| `SSC006` | `[ServiceRegistrationItem]` class must implement `IServiceRegistration` or `IServiceRegistration<TContext>` |
| `SSC007` | `[InjectableDependency]` target must be concrete (non-abstract, non-static) and accessible (`public`/`internal`) |
| `SSC008` | `[InjectableDependency<T>]` class must implement or inherit `T` |
| `SSC009` | `[ServiceRegistrationItem]` class must be non-generic, accessible, and have an accessible parameterless constructor |
| `SSC010` | `[ServiceProviderOperationItem]` class must be `sealed` |
| `SSC011` | `[ServiceProviderOperationItem]` class must implement `IServiceProviderOperation` or `IServiceProviderOperation<TContext>` |
| `SSC012` | `[ServiceProviderOperationItem]` class must be non-generic, accessible, and have an accessible parameterless constructor |
| `SSC013` | `[ServiceProviderOperationItem]` cannot use `CancellationToken` as `TContext` |
