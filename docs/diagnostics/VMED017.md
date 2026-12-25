# VMED017: Cancellation token is not passed on

When a user closes the browser, the work should stop. It only does when every call in a handler or behavior receives the token. Passing `CancellationToken.None` is accepted as a decision.

```csharp
public async ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken) =>
    await db.Orders.FirstOrDefaultAsync(o => o.Id == request.Id); // VMED017
```

## How to fix it

Pass the token of the method. A code fix does it.

```csharp
await db.Orders.FirstOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
```
