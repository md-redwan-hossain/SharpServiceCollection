# Multi-Project Modular Orchestration

In modular monoliths and large solutions, `IServiceCollection` setup is typically split across many files and feature projects (database, messaging, auth, background workers, and module DI wiring). `[ServiceRegistrationItem]` lets the source generator discover every registration class across the host and referenced assemblies, sort them by `Priority`, and generate a single startup orchestration method.

## 1. Create a Registration Item

Mark a `sealed`, non-generic, accessible (`public` or `internal`) class with an accessible parameterless constructor using `[ServiceRegistrationItem]`, and implement `IServiceRegistration` or `IServiceRegistration<TContext>`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Generated;
using SharpServiceCollection.Interfaces;

[ServiceRegistrationItem(Priority = 10)]
public sealed class OrdersRegistration : IServiceRegistration
{
    public Task RegisterAsync(IServiceCollection services)
    {
        services.AddAttributedServices();
        services.AddSingleton<OrderNumberGenerator>();
        return Task.CompletedTask;
    }
}
```

Both implicit and explicit interface implementations (`Task IServiceRegistration.RegisterAsync(IServiceCollection services)`) are supported.

`IServiceRegistration.RegisterAsync` intentionally takes no `CancellationToken` because it executes during host startup (`Program.cs`) before `IHostApplicationLifetime` exists.

## 2. Pass Context with `IServiceRegistration<TContext>`

When modules need `IConfiguration`, `IHostEnvironment`, or custom startup options, implement `IServiceRegistration<TContext>`:

```csharp
public sealed record AppStartupContext(
    IConfiguration Configuration,
    IHostEnvironment Environment);

[ServiceRegistrationItem(Priority = 20)]
public sealed class PaymentsRegistration : IServiceRegistration<AppStartupContext>
{
    public Task RegisterAsync(IServiceCollection services, AppStartupContext context)
    {
        services.AddSingleton(context.Configuration);
        return Task.CompletedTask;
    }
}
```

The root generator groups registrations by `TContext` and creates a matching `AddServiceRegistrationItemsAsync(context)` overload for each distinct context type.

## 3. Enable the Host Project

Mark the host assembly with `[assembly: ServiceRegistrationRoot]` (recommended):

```csharp
using SharpServiceCollection.Attributes;

[assembly: ServiceRegistrationRoot]
```

Or enable it via MSBuild in the host `.csproj`:

```xml
<PropertyGroup>
    <ServiceRegistrationRoot>true</ServiceRegistrationRoot>
</PropertyGroup>
```

Then invoke the generated orchestration overloads in `Program.cs`:

```csharp
using SharpServiceCollection.Generated;

var builder = WebApplication.CreateBuilder(args);

await builder.Services.AddServiceRegistrationItemsAsync();
await builder.Services.AddServiceRegistrationItemsAsync(
    new AppStartupContext(builder.Configuration, builder.Environment));
```

## Ordering & Multi-Project Scaling

- Each module project generates a small public aggregator class (`ServiceRegistrationAggregator_{SanitizedAssemblyName}`) with zero-padded method indices (`RegisterAsync_{Priority}_{index:D6}`) so projects with 11+ same-priority items preserve exact alphabetical order.
- Higher `Priority` runs first; negative priorities run after default `0`. Ties sort by full type name (`StringComparer.Ordinal`).
- Only assemblies marked as `ServiceRegistrationRoot` scan referenced assemblies for aggregators, keeping IDE incremental builds fast in non-root class libraries across 30k-40k class solutions.
- The root extension class (`GeneratedServiceRegistrationExtensions`) is `internal`, so multiple host projects in the same solution never collide with `CS0433`.
