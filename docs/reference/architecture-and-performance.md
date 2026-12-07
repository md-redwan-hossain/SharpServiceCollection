# Architecture & 30k–40k Class Performance

`SharpServiceCollection` is engineered for large multi-project .NET solutions (30,000 to 40,000+ classes) where IDE typing latency, Native AOT compatibility, and zero-collision assembly aggregation matter.

## Three Isolated Incremental Pipelines

`SharpServiceCollection.Generators` runs three independent `IIncrementalGenerator` implementations:

| Generator | Attribute Trigger | Emitted Output |
| --- | --- | --- |
| `InjectableDependencyGenerator` | `[InjectableDependency]`, `[InjectableDependency<T>]` | `SharpServiceCollection.InjectableDependency.Generated.g.cs` |
| `ServiceRegistrationGenerator` | `[ServiceRegistrationItem]` | `ServiceRegistration.Aggregator.g.cs` + root `ServiceRegistration.g.cs` |
| `ServiceProviderOperationGenerator` | `[ServiceProviderOperationItem]` | `ServiceProviderOperation.Aggregator.g.cs` + root `ServiceProviderOperation.g.cs` |

Because the pipelines are completely separate, editing a `[ServiceRegistrationItem]` class never invalidates `ServiceProviderOperationGenerator` or `InjectableDependencyGenerator` caches.

## Roslyn Incremental Caching Guarantees

1. **Indexed Attribute Filtering (`ForAttributeWithMetadataName`):** The compiler never walks all syntax trees in a 40k-class project; it only invokes the transform on `ClassDeclarationSyntax` and `RecordDeclarationSyntax` nodes carrying the exact attribute metadata name.
2. **Diagnostic-Stripped `.Collect()`:** `PendingDiagnostic` (which carries `SourceLocationInfo` line and span positions) is separated from `Descriptors` *before* `.Collect()`. Pressing Enter or adding comments above a class with a diagnostic never busts downstream `.g.cs` emission caches.
3. **Value-Equatable Models Only:** Pipeline stages store only `readonly record struct` / `sealed record` DTOs and `EquatableArray<T>`—never `ISymbol`, `SyntaxNode`, `Compilation`, or `Location`.
4. **Root-Gated Referenced Assembly Scanning:** `FindReferencedAggregators` only executes when `[assembly: ServiceRegistrationRoot]` or `[assembly: ServiceProviderOperationRoot]` (or the corresponding MSBuild property) is enabled. Non-root class libraries perform zero referenced-assembly scans.
5. **Framework Assembly Fast-Skip & Symbol Equality:** Root scans immediately skip `System`, `System.*`, `Microsoft.*`, `mscorlib`, and `netstandard`, look up the single expected aggregator type via `GetTypeByMetadataName` (`O(1)`), and compare parameter types via `SymbolEqualityComparer.Default` instead of allocating `ToDisplayString()` strings.

## Collision Prevention (`CS0433` / `CS0121` / `CS0111`)

- **Sanitized Unique Assembly Names:** `AssemblyNameSanitizer.SanitizeUnique` replaces non-identifier characters, trims trailing underscores, and appends an 8-character FNV-1a hash of the raw assembly name whenever sanitization changed it (preventing `App.Core` vs `App_Core` collisions).
- **Direct `Task` Forwarding:** `ServiceRegistrationAggregator_*` methods return `Task` directly without `async`/`await` state machines, avoiding thousands of unnecessary `IAsyncStateMachine` structs in large solutions.
- **`internal` Root Extensions:** `GeneratedServiceRegistrationExtensions` and `GeneratedServiceProviderOperationExtensions` are `internal` so multiple host/test projects in one solution never conflict.
- **Canonical `TContext` Signatures:** Root overloads are grouped by canonical CLR type (`dynamic` -> `object`, tuple element names stripped, nullable annotations normalized) while preserving the exact nullable cast type inside each aggregator.

::: warning `InternalsVisibleTo` and `AddAttributedServices()`
If Assembly A has `[assembly: InternalsVisibleTo("Assembly.B")]` and both assemblies use `[InjectableDependency]`, calling `services.AddAttributedServices()` inside Assembly B can be ambiguous (`CS0121`) because both `internal` wrappers are visible. Call the assembly-specific public method `services.AddAttributedServicesFrom_{AssemblyName}()` instead.
:::

## See Also

- [Configuration & Opt-Out](/reference/configuration-and-opt-out)
- [Diagnostics Reference (`SSC001`–`SSC013`)](/reference/diagnostics)
- [Multi-Project Modular Orchestration](/service-registration/modular-orchestration)
- [Post-Build Operations (`IServiceProviderOperation`)](/service-registration/post-build-operations)
