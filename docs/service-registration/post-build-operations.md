# Post-Build Operations (`IServiceProviderOperation`)

Use `[ServiceProviderOperationItem]` with `IServiceProviderOperation` or `IServiceProviderOperation<TContext>` for startup or command-driven work that runs **after** `builder.Build()` using the built `IServiceProvider` (database migrations, seeding, storage bucket checks, or cache warmup).

> **Prerequisite:** Root generation for post-build operations is strictly separate from `ServiceRegistrationRoot`. Add `[assembly: ServiceProviderOperationRoot]` to your host project's `AssemblyInfo.cs` (or `<ServiceProviderOperationRoot>true</ServiceProviderOperationRoot>` in its `.csproj`) so `ExecuteServiceProviderOperationsAsync(...)` is generated.

## Interfaces

```csharp
namespace SharpServiceCollection.Interfaces;

public interface IServiceProviderOperation
{
    Task ExecuteAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default);
}

public interface IServiceProviderOperation<in TContext>
{
    Task ExecuteAsync(IServiceProvider serviceProvider, TContext context, CancellationToken cancellationToken = default);
}
```

## Separating Startup Work vs. CLI Commands

Because the generator groups overloads by `TContext`, you can run general startup checks on every boot while isolating destructive or one-off commands (`--migrate`, `--seed`, S3 setup) behind dedicated marker contexts:

::: code-group

```csharp [CLI Command (TContext)]
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Interfaces;

public sealed record DbSetupContext(bool DryRun = false);

[ServiceProviderOperationItem(Priority = 200)] // Runs first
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

[ServiceProviderOperationItem(Priority = 100)] // Runs after migration
public sealed class SeedOperation : IServiceProviderOperation<DbSetupContext>
{
    public async Task ExecuteAsync(
        IServiceProvider serviceProvider,
        DbSetupContext context,
        CancellationToken cancellationToken = default)
    {
        if (context.DryRun) return;
        var seeder = serviceProvider.GetRequiredService<IDataSeeder>();
        await seeder.SeedAsync(cancellationToken);
    }
}
```

```csharp [Always-On Startup (Contextless)]
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Interfaces;

[ServiceProviderOperationItem(Priority = 50)]
public sealed class S3BucketCheckOperation : IServiceProviderOperation
{
    public async Task ExecuteAsync(
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        var s3 = serviceProvider.GetRequiredService<IS3Client>();
        var config = serviceProvider.GetRequiredService<IConfiguration>();
        await s3.EnsureBucketExistsAsync(config["S3:BucketName"]!, cancellationToken);
    }
}
```

```csharp [Program.cs]
using SharpServiceCollection.Generated;

var builder = WebApplication.CreateBuilder(args);
await builder.Services.AddServiceRegistrationItemsAsync(builder.Configuration);

var app = builder.Build();

// Selective CLI mode: runs only DbSetupContext operations and exits
if (args.Contains("--db-setup"))
{
    var dryRun = args.Contains("--dry-run");
    await app.Services.ExecuteServiceProviderOperationsAsync(
        new DbSetupContext(dryRun),
        app.Lifetime.ApplicationStopping);
    return;
}

// Normal web startup: runs only contextless IServiceProviderOperation items
await app.Services.ExecuteServiceProviderOperationsAsync(app.Lifetime.ApplicationStopping);

app.MapControllers();
await app.RunAsync();
```

:::

## Enabling Root Generation

::: code-group

```csharp [AssemblyInfo.cs (Recommended)]
using SharpServiceCollection.Attributes;

[assembly: ServiceProviderOperationRoot]
```

```xml [Host.csproj]
<PropertyGroup>
    <ServiceProviderOperationRoot>true</ServiceProviderOperationRoot>
</PropertyGroup>
```

:::

::: warning Why `host.Services` won't throw `Cannot resolve scoped service from root provider`
When you call `app.Services.ExecuteServiceProviderOperationsAsync(...)`, the generated aggregator creates a fresh `AsyncServiceScope` (`CreateAsyncScope()`, or `CreateScope()` on older `DI.Abstractions`) **around each individual operation** and passes `scope.ServiceProvider` into `ExecuteAsync`.

This guarantees:
1. `Scoped` and `IAsyncDisposable` services (`DbContext`, `IDbMigrator`, `IUnitOfWork`) resolve cleanly even with `ValidateScopes = true`.
2. Each operation's `DbContext` and database connections are disposed immediately before the next operation starts.
3. If you pass `WebApplication` or `IHost` as `TContext`, always resolve services from the first `serviceProvider` parameter rather than `context.Services` (which points to the root container).
:::

## Contract & Behavior Summary

| Rule / Behavior | Diagnostic | Details |
| --- | --- | --- |
| Must be `sealed` | `SSC010` | Classes and records with `[ServiceProviderOperationItem]` must be `sealed`. |
| Must implement contract | `SSC011` | Must implement `IServiceProviderOperation` or one or more `IServiceProviderOperation<TContext>` interfaces. |
| Must be instantiable | `SSC012` | Must be non-generic, `public` or `internal`, not nested inside a generic outer type, and have an accessible parameterless (or single all-optional) constructor without unsatisfied `required` members. |
| `TContext` cannot be `CancellationToken` | `SSC013` | `CancellationToken` is already a parameter on `ExecuteAsync`; use `IServiceProviderOperation` instead. |
| `TContext` accessibility | `SSC012` | `TContext` (including type arguments) must be `public`. |
| Cancellation & null guard | — | Throws `ArgumentNullException` if `serviceProvider` is `null`; checks `cancellationToken.ThrowIfCancellationRequested()` before each operation and forwards `cancellationToken` into `ExecuteAsync`. |

## Ordering & Multi-Project Scaling

- Higher `Priority` values run first, with deterministic alphabetical tie-breaking by fully qualified type name (`StringComparer.Ordinal`).
- Each module emits its own `public static class ServiceProviderOperationAggregator_{UniqueAssemblyName}` with zero-padded `ExecuteAsync_{Priority}_{index:D6}` methods, and the root assembly emits `internal static class GeneratedServiceProviderOperationExtensions`.
- Cross-assembly aggregator discovery runs only in assemblies opted in via `ServiceProviderOperationRoot` and skips `System.*` / `Microsoft.*` framework assemblies.

## See Also

- [Multi-Project Modular Orchestration](/service-registration/modular-orchestration)
- [Architecture & 30k–40k Class Performance](/reference/architecture-and-performance)
- [Configuration & Opt-Out](/reference/configuration-and-opt-out)
- [Diagnostics Reference (`SSC001`–`SSC013`)](/reference/diagnostics)
