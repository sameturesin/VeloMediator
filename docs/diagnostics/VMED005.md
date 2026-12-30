# VMED005: Handler cannot be registered

Generated code registers the handler, so it must be able to name it. `private` nested classes and `file` classes are not supported.

```csharp
public static class Orders
{
    private sealed class Handler : IRequestHandler<GetOrder, Order> { /* ... */ } // VMED005
}
```

A generic handler is registered once for each type that it can be meant for. The generator must be able to find these types:

```csharp
internal sealed class Audit<T> : INotificationHandler<EntityCreated<T>> { /* ... */ } // VMED005: for which types?
```

## How to fix it

Make the class `internal`. Give a generic handler one type parameter with a constraint that belongs to your application, and that at least one type fulfills:

```csharp
internal sealed class Audit<T> : INotificationHandler<EntityCreated<T>> where T : IEntity { /* ... */ }
```

Or name the types yourself, for example when the handler has several type parameters:

```csharp
[MediatorModule, ModuleHandler(typeof(Audit<Order>)), ModuleHandler(typeof(Audit<Customer>))]
public sealed partial class ShopModule;
```

See [generic messages](../guide/messages.md#one-handler-for-many-types).
