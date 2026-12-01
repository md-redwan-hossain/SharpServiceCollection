# Attributed DI: Getting Started

Decorate concrete, accessible (`public` or `internal`) service classes with `[InjectableDependency]` or `[InjectableDependency<T>]` and call the generated `AddAttributedServices()` extension method during startup.

## Lifetimes

`InstanceLifetime` maps directly to standard Microsoft.Extensions.DependencyInjection lifetimes:

| `InstanceLifetime` | Behavior |
| --- | --- |
| `Singleton` | One instance for the application lifetime |
| `Scoped` | One instance per service scope (such as an HTTP request) |
| `Transient` | A new instance every time the service is requested |

## Registration Targets (`ResolveBy`)

### Register by Concrete Class (`ResolveBy.Self`)

```csharp
[InjectableDependency(InstanceLifetime.Transient, ResolveBy.Self)]
public sealed class TokenGenerator
{
    public string Create() => Guid.NewGuid().ToString("N");
}
```

### Register by Convention Interface (`ResolveBy.MatchingInterface`)

Matches `I{ClassName}` across directly declared and inherited interfaces (`AllInterfaces`):

```csharp
public interface IOrderService { }

[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
public sealed class OrderService : IOrderService { }
```

If no `I{ClassName}` interface is implemented, the generator reports error `SSC002`.

### Register All Implemented Interfaces (`ResolveBy.ImplementedInterface`)

Registers the class for every interface it implements (including inherited interfaces), automatically excluding framework noise interfaces (`IDisposable`, `IAsyncDisposable`, `ICloneable`, `IComparable`, `IComparable<T>`, `IEquatable<T>`, `IStructuralComparable`, `IStructuralEquatable`, and `ISerializable`):

```csharp
[InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
public sealed class PaymentService : ICardPayment, IRefunds, IDisposable
{
    public void Dispose() { }
    // Registered for ICardPayment and IRefunds (IDisposable is excluded).
}
```

### Register an Explicit Service Type (`[InjectableDependency<T>]`)

Use the generic attribute when the service type does not follow `I{ClassName}`:

```csharp
[InjectableDependency<IMessageHandler>(InstanceLifetime.Singleton)]
public sealed class WelcomeMessageHandler : IMessageHandler { }
```

The class must implement or inherit `T`; otherwise the generator reports `SSC008`.

## Calling Generated Registration Methods

Inside the same assembly:

```csharp
using SharpServiceCollection.Generated;

services.AddAttributedServices();
```

From a host project registering services in a referenced module assembly (for example `My.Module.Application`):

```csharp
using SharpServiceCollection.Generated;

services.AddAttributedServicesFrom_My_Module_Application();
```

Each assembly generates its own uniquely named static class (`GeneratedServiceCollectionExtensions_{SanitizedAssemblyName}`), preventing `CS0433` or `CS0121` collisions across multi-project solutions.
