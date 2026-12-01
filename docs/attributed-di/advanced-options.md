# Keys, Enumerables, Priority & Open Generics

Both `[InjectableDependency]` and `[InjectableDependency<T>]` inherit from `InjectableDependencyAttributeBase` and share these named options:

| Option | Type | Default | Purpose |
| --- | --- | --- | --- |
| `TryAdd` | `bool` | `true` | Uses `TryAdd*` when `true` so existing registrations are preserved; uses `Add*` when `false`. |
| `Key` | `string` | `""` | Registers a keyed service when non-empty. |
| `Enumerable` | `bool` | `false` | Uses `TryAddEnumerable` so multiple implementations resolve via `IEnumerable<T>` or `GetKeyedServices<T>(key)`. Requires `TryAdd = true` (`SSC001`). |
| `Priority` | `int` | `0` | Controls registration order (higher runs first; negative values run after `0`). |

## Keyed Services

```csharp
[InjectableDependency<IMessageHandler>(InstanceLifetime.Transient, Key = "welcome")]
public sealed class WelcomeMessageHandler : IMessageHandler { }
```

Resolve with standard .NET keyed DI APIs:

```csharp
var handler = serviceProvider.GetRequiredKeyedService<IMessageHandler>("welcome");
```

## Multiple Implementations (`Enumerable = true`)

Set `Enumerable = true` (with default `TryAdd = true`) to register multiple implementations for the same service type. This also works together with `Key`:

```csharp
[InjectableDependency<IValidator<Order>>(InstanceLifetime.Singleton, Enumerable = true)]
public sealed class PaymentValidator : IValidator<Order> { }

[InjectableDependency<IValidator<Order>>(InstanceLifetime.Singleton, Enumerable = true)]
public sealed class AddressValidator : IValidator<Order> { }

// Keyed enumerable registrations are also supported:
[InjectableDependency<IHandler>(InstanceLifetime.Scoped, Key = "billing", Enumerable = true)]
public sealed class InvoiceHandler : IHandler { }

[InjectableDependency<IHandler>(InstanceLifetime.Scoped, Key = "billing", Enumerable = true)]
public sealed class ReceiptHandler : IHandler { }
```

## Priority and Deterministic Tie-Breaking

Registrations are sorted by:

1. `Priority` descending (higher values run first).
2. Fully qualified implementation type name ascending (`StringComparer.Ordinal`).

Sorting happens before deduplication, so if duplicate attributes appear with different priorities, the higher priority always wins. Using full type names guarantees identical ordering across OSes and builds even when two namespaces define classes with the same short name.

- With `TryAdd = true`, the highest-priority registration wins.
- With `TryAdd = false`, later (lower-priority) `Add*` calls override the default resolution.

## Open Generic Services

Open generic classes work with `ResolveBy.Self`, `ResolveBy.MatchingInterface`, and `ResolveBy.ImplementedInterface` in both source generation and reflection:

```csharp
public interface IRepository<T> { }

[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class Repository<T> : IRepository<T> { }
```

The source generator emits unbound generic `typeof` expressions:

```csharp
services.TryAddScoped(typeof(global::MyApp.IRepository<>), typeof(global::MyApp.Repository<>));
```
