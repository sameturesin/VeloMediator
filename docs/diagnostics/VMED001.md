# VMED001: Request has no handler

A message was declared, but nothing handles it. Sending it would throw.

```csharp
public sealed record GetOrder(int Id) : IQuery<Order>; // VMED001
```

## How to fix it

Add a handler, or delete the message.

```csharp
internal sealed class GetOrderHandler : IRequestHandler<GetOrder, Order> { /* ... */ }
```
