# SharpServiceCollection

`SharpServiceCollection` is a lightweight, compile-time, AOT-friendly .NET library for declarative `IServiceCollection` registration and modular startup orchestration.

## Installation

Install the single NuGet package. It bundles the runtime reflection helpers, public attributes and interfaces, Roslyn source generators, IDE code fixes, and bundled AI agent skill:

```powershell
dotnet add package SharpServiceCollection
```

The source generators require a .NET 8+ SDK (Visual Studio 17.8+) so the Roslyn host can load the analyzers automatically during build.

## Two Core Capabilities

| Capability | Purpose | Entry Point |
| --- | --- | --- |
| **Attributed DI** | Mark service classes with `[InjectableDependency]` or `[InjectableDependency<T>]` so they register automatically without manual boilerplate. | `services.AddAttributedServices()` (generated) or `services.AddServicesFromAssembly(...)` (reflection) |
| **Modular Registration** | Split custom `IServiceCollection` wiring across files and projects with `[ServiceRegistrationItem]` and execute everything in deterministic `Priority` order from the host. | `await services.AddServiceRegistrationItemsAsync()` |

## Quick Start

```csharp
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Enums;
using SharpServiceCollection.Generated;

public interface IEmailSender
{
    Task SendAsync(string address, string message);
}

[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class EmailSender : IEmailSender
{
    public Task SendAsync(string address, string message) => Task.CompletedTask;
}

var builder = WebApplication.CreateBuilder(args);

// Generated at compile time for the current assembly:
builder.Services.AddAttributedServices();
```

## Choosing Source Generation vs Reflection

- **Source generation (recommended):** Zero runtime assembly scanning, AOT and trimming friendly, compile-time validation (`SSC001`-`SSC009`), and built for large multi-project solutions (30,000+ classes).
- **Reflection:** Useful for dynamically loaded plugin assemblies or gradual migration. Uses an `IsDefined` pre-check on `InjectableDependencyAttributeBase` to avoid instantiating unrelated attributes on non-service classes.

## Next Steps

- [Attributed DI: Getting Started](/attributed-di/getting-started)
- [Keys, Enumerables, Priority & Open Generics](/attributed-di/advanced-options)
- [Multi-Project Modular Orchestration](/service-registration/modular-orchestration)
- [Diagnostics Reference (SSC001-SSC009)](/reference/diagnostics)
