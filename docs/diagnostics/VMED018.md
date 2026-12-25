# VMED018: Query changes data

Behaviors rely on the difference: queries may be cached or tried again, and they run without a transaction. A query that writes breaks all three. The analyzer looks for `SaveChanges`, `ExecuteUpdate` and `ExecuteDelete`.

```csharp
internal sealed class GetOrderHandler(OrdersDbContext db) : IRequestHandler<GetOrder, Order>
{
    public async ValueTask<Order> Handle(GetOrder request, CancellationToken cancellationToken)
    {
        /* ... */
        await db.SaveChangesAsync(cancellationToken); // VMED018
    }
}
```

## How to fix it

Declare the message as `ICommand<TResponse>`, or move the change to a command of its own.
