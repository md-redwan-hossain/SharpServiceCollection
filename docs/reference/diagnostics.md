# Diagnostics (`SSC001`-`SSC013`)

The Roslyn source generators validate attributes and registration classes at compile time so configuration mistakes fail immediately in the IDE and CI rather than at runtime.

## Diagnostic Table

| ID | Severity | Cause | How to Fix |
| --- | --- | --- | --- |
| `SSC001` | Error | `Enumerable = true` combined with `TryAdd = false` | Set `TryAdd = true` or remove `TryAdd = false` (code fix available). |
| `SSC002` | Error | `ResolveBy.MatchingInterface` used on a class that does not implement `I{ClassName}` | Implement `I{ClassName}`, switch to `ResolveBy.Self` (code fix available), or use `[InjectableDependency<T>]`. |
| `SSC003` | Error | Invalid `InstanceLifetime` enum value | Use `Singleton`, `Scoped`, or `Transient` (code fix available). |
| `SSC004` | Error | Invalid `ResolveBy` enum value | Use `Self`, `ImplementedInterface`, or `MatchingInterface` (code fix available). |
| `SSC005` | Error | Class marked with `[ServiceRegistrationItem]` is not `sealed` | Add the `sealed` modifier (code fix available; inserts `sealed` before `partial`). |
| `SSC006` | Error | Class marked with `[ServiceRegistrationItem]` does not implement `IServiceRegistration` or `IServiceRegistration<TContext>` | Implement `IServiceRegistration` / `IServiceRegistration<TContext>`, or remove `[ServiceRegistrationItem]` (code fixes available). |
| `SSC007` | Error | Class marked with `[InjectableDependency]` is `abstract`, `static`, `file`-local, or nested `private` | Remove the attribute from abstract/static base classes, or make the class `public` or `internal`. |
| `SSC008` | Error | Class marked with `[InjectableDependency<T>]` does not implement or inherit `T` | Implement or inherit `T`, or update the generic type argument on the attribute. |
| `SSC009` | Error | Class marked with `[ServiceRegistrationItem]` is generic, inaccessible (`file` or nested `private`), or lacks an accessible parameterless constructor | Make the registration class non-generic, `public` or `internal`, and provide a `public` or `internal` parameterless constructor. |
| `SSC010` | Error | Class marked with `[ServiceProviderOperationItem]` is not `sealed` | Add the `sealed` modifier (code fix available; inserts `sealed` before `partial`). |
| `SSC011` | Error | Class marked with `[ServiceProviderOperationItem]` does not implement `IServiceProviderOperation` or `IServiceProviderOperation<TContext>` | Implement `IServiceProviderOperation` / `IServiceProviderOperation<TContext>`, or remove `[ServiceProviderOperationItem]` (code fixes available). |
| `SSC012` | Error | Class marked with `[ServiceProviderOperationItem]` is generic, inaccessible (`file` or nested `private`), or lacks an accessible parameterless constructor | Make the operation class non-generic, `public` or `internal`, and provide a `public` or `internal` parameterless constructor. |
| `SSC013` | Error | Class marked with `[ServiceProviderOperationItem]` implements `IServiceProviderOperation<CancellationToken>` | Implement `IServiceProviderOperation` instead, because `CancellationToken` is already passed to `ExecuteAsync`. |

## Bundled IDE Code Fixes

`SharpServiceCollection` automatically bundles `SharpServiceCollectionCodeFixProvider` under `analyzers/dotnet/cs`. In Visual Studio and JetBrains Rider, light-bulb quick fixes are offered for `SSC001` through `SSC006`, `SSC010`, and `SSC011`, including support for:

- Both short attribute names (`[InjectableDependency]`) and full names (`[InjectableDependencyAttribute]`).
- Named constructor arguments (`lifetime:`, `resolveBy:`).
- `partial` classes (`public partial class` becomes `public sealed partial class`).
