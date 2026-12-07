# Multi-Project Modular Orchestration

In modular monoliths and large solutions, `IServiceCollection` setup is typically split across many files and feature projects (persistence, messaging, auth, background workers, and module DI wiring). `[ServiceRegistrationItem]` lets the source generator discover every registration class or record across the host and referenced assemblies, sort them by `Priority`, and generate a single compile-time orchestration call.

> **Prerequisite:** Add `[assembly: ServiceRegistrationRoot]` to your startup/host project's `AssemblyInfo.cs` (or `<ServiceRegistrationRoot>true</ServiceRegistrationRoot>` in its `.csproj`) so `AddServiceRegistrationItemsAsync(...)` is generated for that host.

## 1. Create a Registration Item

Mark a `sealed`, non-generic, `public` or `internal` class (or `record`) with `[ServiceRegistrationItem]` and implement `IServiceRegistration` or `IServiceRegistration<TContext>`:

::: code-group

```csharp [Contextless (IServiceRegistration)]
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

```csharp [Context-Aware (TContext)]
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Interfaces;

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

```csharp [Record + Explicit Interface]
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Interfaces;

[ServiceRegistrationItem(Priority = 5)]
internal sealed record MetricsRegistration : IServiceRegistration
{
    Task IServiceRegistration.RegisterAsync(IServiceCollection services)
    {
        services.AddSingleton<MetricsSink>();
        return Task.CompletedTask;
    }
}
```

:::

::: tip Why `IServiceRegistration` has no `CancellationToken`
`RegisterAsync` runs during DI container setup in `Program.cs` before `builder.Build()` and `IHostApplicationLifetime` exist. For cancellable post-`Build()` work against the built container, use [`IServiceProviderOperation`](/service-registration/post-build-operations).
:::

## 2. Enable the Host Project

::: code-group

```csharp [AssemblyInfo.cs (Recommended)]
using SharpServiceCollection.Attributes;

[assembly: ServiceRegistrationRoot]
```

```xml [Host.csproj]
<PropertyGroup>
    <ServiceRegistrationRoot>true</ServiceRegistrationRoot>
</PropertyGroup>
```

:::

Invoke the generated overloads in `Program.cs` before `builder.Build()`:

```csharp
using SharpServiceCollection.Generated;

var builder = WebApplication.CreateBuilder(args);

await builder.Services.AddServiceRegistrationItemsAsync();
await builder.Services.AddServiceRegistrationItemsAsync(
    new AppStartupContext(builder.Configuration, builder.Environment));

var app = builder.Build();
```

## Contract & `TContext` Rules

| Rule | Diagnostic | Details |
| --- | --- | --- |
| Must be `sealed` | `SSC005` | Classes and records with `[ServiceRegistrationItem]` must be `sealed`. |
| Must implement contract | `SSC006` | Must implement `IServiceRegistration` or one or more `IServiceRegistration<TContext>` interfaces. |
| Must be instantiable | `SSC009` | Must be non-generic, `public` or `internal`, not nested inside a generic outer type, and have an accessible parameterless (or single all-optional) constructor. Types with `required` members require `[SetsRequiredMembers]` on that constructor. |
| `TContext` accessibility | `SSC009` | `TContext` (including type arguments) must be `public` so module aggregators can expose it publicly. |
| `TContext` overload grouping | — | Overloads are grouped by canonical CLR signature (`dynamic` normalizes to `object`; tuple element names are ignored; `string` and `string?` share one overload while preserving nullable cast fidelity). |
| Null guard & return value | — | Throws `ArgumentNullException` if `services` is `null`; returns `Task<IServiceCollection>` for fluent chaining. |

## Ordering & Multi-Project Scaling

- **Priority order:** Higher `Priority` runs first; negative priorities (including `int.MinValue`) run after `0`. Ties sort deterministically by fully qualified type name (`StringComparer.Ordinal`).
- **Zero-padded aggregator methods:** Each module generates a public `ServiceRegistrationAggregator_{UniqueAssemblyName}` with `RegisterAsync_{Priority}_{index:D6}` methods, preserving exact alphabetical order even with 11+ same-priority items.
- **Root-gated scanning:** Only `ServiceRegistrationRoot` projects scan referenced assemblies for aggregators, keeping incremental IDE builds fast in 30k–40k class solutions.
- **No `CS0433` across hosts:** `GeneratedServiceRegistrationExtensions` is emitted as `internal`, so multiple host projects in the same solution never collide.

## See Also

- [Post-Build Operations (`IServiceProviderOperation`)](/service-registration/post-build-operations)
- [Architecture & 30k–40k Class Performance](/reference/architecture-and-performance)
- [Configuration & Opt-Out](/reference/configuration-and-opt-out)
- [Diagnostics Reference (`SSC001`–`SSC013`)](/reference/diagnostics)
