# Reflection Registration

Use the reflection-based APIs when assemblies are loaded dynamically at runtime (such as plugin architectures) or while migrating an existing codebase to source generation.

## Extension Methods

```csharp
using SharpServiceCollection.Extensions;

services.AddServicesFromCurrentAssembly();
services.AddServicesFromAssembly(pluginAssembly);
services.AddServicesFromAssemblyContaining<PluginMarker>();
services.AddServicesFromAssemblyContaining(typeof(PluginMarker));
```

All entry points validate `services`, `assembly`, and `type` and throw `ArgumentNullException` if `null` is passed.

## Performance on Large Assemblies

When scanning assemblies with tens of thousands of types, `AddServicesFromAssembly`:

1. Skips non-class and abstract types before touching attribute metadata.
2. Uses `implType.IsDefined(typeof(InjectableDependencyAttributeBase), inherit: false)` so unrelated attributes on DTOs, entities, or controllers are never instantiated.
3. Instantiates only `InjectableDependencyAttributeBase` attributes on matching service classes.

## Parity with Source Generation

Reflection registration matches the source generator behavior for:

- `Priority` descending, then full type name (`StringComparer.Ordinal`) ascending.
- Keyed services and keyed `Enumerable = true` (`ServiceDescriptor.DescribeKeyed` + `TryAddEnumerable`).
- Inherited interfaces and exclusion of framework noise interfaces (`IDisposable`, `IAsyncDisposable`, `ICloneable`, `IComparable`, `IComparable<T>`, `IEquatable<T>`, `IStructuralComparable`, `IStructuralEquatable`, `ISerializable`) for `ResolveBy.ImplementedInterface`.
- Open generic classes (`Repository<T> : IRepository<T>`).
- Assignability validation for `[InjectableDependency<T>]` (throws `InvalidOperationException` if the class does not implement or inherit `T`).
