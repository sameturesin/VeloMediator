# VMED022: Nobody listens to a notification

This is allowed: the publisher does not have to know who listens. It may also mean that a handler was forgotten.

```csharp
public sealed record OrderPlaced(int Id) : INotification; // VMED022
```

## How to fix it

Add a handler, or ignore the hint.

```csharp
internal sealed class SendReceipt : INotificationHandler<OrderPlaced>
{
    public ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) { /* ... */ }
}
```
