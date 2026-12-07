# SharpServiceCollection

`SharpServiceCollection` is a compile-time, AOT-friendly .NET library for declarative `IServiceCollection` registration, multi-project DI orchestration, and post-`Build()` `IServiceProvider` operations.

## Philosophy: Strict `Build()` Lifecycle Separation

In large modular .NET applications, startup has two distinct phases separated by `builder.Build()`:

1. **Before `Build()` (`IServiceCollection`):** Register services, `DbContext`, `IDbMigrator`, and options using `[InjectableDependency]` and `[ServiceRegistrationItem]`.
2. **After `Build()` (`IServiceProvider`):** Execute work against the built container (database migrations, seeding, storage bucket checks, cache warmup) using `[ServiceProviderOperationItem]` inside isolated DI scopes.

Keeping these contracts separate avoids forcing dummy methods on pure DI registrations, prevents `TContext` coupling across `Build()`, and ensures scoped services (`DbContext`, `IDbMigrator`) are never resolved from the root provider.

## Package Matrix

Install **one** NuGet package (`SharpServiceCollection`, `netstandard2.0` runtime + Roslyn `4.8+` analyzers). It bundles everything in a single dependency with `Microsoft.Extensions.DependencyInjection.Abstractions` (`>= 8.0.0`):

| Component | Purpose |
| --- | --- |
| `SharpServiceCollection.dll` | Runtime reflection helpers (`AddServicesFromAssembly`, `AddServicesFromAssemblyContaining<T>`, `AddServicesFromCurrentAssembly`). |
| `SharpServiceCollection.Dependencies.dll` | Public attributes (`[InjectableDependency]`, `[ServiceRegistrationItem]`, `[ServiceProviderOperationItem]`, root/opt-out markers), enums (`InstanceLifetime`, `ResolveBy`), and interfaces (`IServiceRegistration`, `IServiceProviderOperation`). |
| `SharpServiceCollection.Generators.dll` | Three independent Roslyn incremental source generators (`InjectableDependencyGenerator`, `ServiceRegistrationGenerator`, `ServiceProviderOperationGenerator`). |
| `SharpServiceCollection.CodeFixes.dll` | Bundled IDE light-bulb quick fixes (`SSC001`–`SSC006`, `SSC010`, `SSC011`). |
| `skills/sharp-service-collection/SKILL.md` | Bundled NuGet Agent Skill for AI coding assistants. |

## Install

::: code-group

```powershell [.NET CLI]
dotnet add package SharpServiceCollection
```

```xml [PackageReference]
<PackageReference Include="SharpServiceCollection" Version="1.4.0" />
```

:::

> **SDK Requirement:** The Roslyn source generators require a .NET 8+ SDK (Visual Studio 17.8+ / Rider 2023.3+).

## Three Core Capabilities

| Capability | Phase | Attribute / Contract | Generated Entry Point |
| --- | --- | --- | --- |
| **Attributed DI** | Before `Build()` | `[InjectableDependency]` / `[InjectableDependency<T>]` | `services.AddAttributedServices()` (or reflection) |
| **Modular Registration** | Before `Build()` | `[ServiceRegistrationItem]` + `IServiceRegistration` / `<TContext>` | `await services.AddServiceRegistrationItemsAsync(...)` |
| **Post-Build Operations** | After `Build()` | `[ServiceProviderOperationItem]` + `IServiceProviderOperation` / `<TContext>` | `await host.Services.ExecuteServiceProviderOperationsAsync(...)` |

## End-to-End Quick Start

```csharp
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Enums;
using SharpServiceCollection.Generated;
using SharpServiceCollection.Interfaces;

[assembly: ServiceRegistrationRoot]
[assembly: ServiceProviderOperationRoot]

// 1. Attributed service (before Build)
[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class EmailSender : IEmailSender
{
    public Task SendAsync(string address, string message) => Task.CompletedTask;
}

// 2. Modular registration (before Build)
[ServiceRegistrationItem(Priority = 100)]
public sealed class CoreRegistration : IServiceRegistration<IConfiguration>
{
    public Task RegisterAsync(IServiceCollection services, IConfiguration config)
    {
        services.AddAttributedServices();
        return Task.CompletedTask;
    }
}

// 3. Post-build operation (after Build, runs in its own AsyncServiceScope)
[ServiceProviderOperationItem(Priority = 100)]
public sealed class WarmupOperation : IServiceProviderOperation
{
    public async Task ExecuteAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        var sender = serviceProvider.GetRequiredService<IEmailSender>();
        await sender.SendAsync("ops@example.com", "Booted");
    }
}
```

In `Program.cs`:

```csharp
var builder = WebApplication.CreateBuilder(args);

await builder.Services.AddServiceRegistrationItemsAsync(builder.Configuration);

var app = builder.Build();

await app.Services.ExecuteServiceProviderOperationsAsync(app.Lifetime.ApplicationStopping);
await app.RunAsync();
```

## Choosing Source Generation vs. Reflection

- **Source generation (recommended):** Zero runtime assembly scanning, Native AOT and trimming friendly, compile-time validation (`SSC001`–`SSC013`), and engineered for 30,000–40,000 class solutions.
- **Reflection:** Useful for dynamically loaded plugin assemblies or gradual migration. Uses an `IsDefined` pre-check on `InjectableDependencyAttributeBase` to skip instantiating unrelated attributes.

## See Also

- [Attributed DI: Getting Started](/attributed-di/getting-started)
- [Keys, Enumerables, Priority & Open Generics](/attributed-di/advanced-options)
- [Multi-Project Modular Orchestration](/service-registration/modular-orchestration)
- [Post-Build Operations (`IServiceProviderOperation`)](/service-registration/post-build-operations)
- [Architecture & 30k–40k Class Performance](/reference/architecture-and-performance)
- [Configuration & Opt-Out](/reference/configuration-and-opt-out)
- [Diagnostics Reference (`SSC001`–`SSC013`)](/reference/diagnostics)
