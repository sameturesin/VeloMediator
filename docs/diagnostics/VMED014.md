# VMED014: Singleton uses a scoped service

A singleton is created once and keeps what it was given. With a `DbContext` that means one connection and one change tracker for all users. The analyzer knows types that derive from `DbContext` and types registered with `AddScoped` or `AddDbContext` in the same project.

```csharp
[HandlerLifetime(Lifetime.Singleton)]
internal sealed class GetOrderHandler(OrdersDbContext db) : IRequestHandler<GetOrder, Order> { /* ... */ } // VMED014
```

## How to fix it

Remove the attribute, so that the handler is scoped. For a behavior, use the default lifetime.
