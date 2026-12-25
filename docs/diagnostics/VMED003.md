# VMED003: Handler returns the wrong type

The response type of a handler must be the one that the request declares. The compiler reports CS0311 at the same place; this message names both types.

```csharp
public sealed record GetOrder(int Id) : IQuery<Order>;
internal sealed class GetOrderHandler : IRequestHandler<GetOrder, string> { /* ... */ } // VMED003
```

## How to fix it

Use the response type of the request.

```csharp
internal sealed class GetOrderHandler : IRequestHandler<GetOrder, Order> { /* ... */ }
```
