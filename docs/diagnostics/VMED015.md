# VMED015: Handler sends another request

The inner request runs the whole pipeline again: a second validation, a second log entry, perhaps a nested transaction. It also hides that one use case depends on another.

```csharp
internal sealed class PlaceOrderHandler(ISender sender) : IRequestHandler<PlaceOrder, int>
{
    public async ValueTask<int> Handle(PlaceOrder request, CancellationToken cancellationToken)
    {
        var customer = await sender.Send(new GetCustomer(request.CustomerId), cancellationToken); // VMED015
        /* ... */
    }
}
```

## How to fix it

Inject the class that does the work. If a second pipeline is what you want, suppress the warning.

```csharp
internal sealed class PlaceOrderHandler(CustomerReader customers) : IRequestHandler<PlaceOrder, int> { /* ... */ }
```
