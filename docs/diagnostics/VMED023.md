# VMED023: Notification handler is never called

A notification goes to the handlers of its exact type, so that it is always clear from the code what runs. A handler for a base type or an interface would silently do nothing.

```csharp
public abstract record OrderEvent(int Id) : INotification;
public sealed record OrderPlaced(int Id) : OrderEvent(Id);

internal sealed class OrderLog : INotificationHandler<OrderEvent> { /* ... */ } // VMED023
```

## How to fix it

Implement the interface once for each concrete notification; one class may do so several times. For something that applies to all of them, write a behavior with a constraint.

```csharp
public sealed class OrderLogBehavior<TNotification> : INotificationBehavior<TNotification>
    where TNotification : OrderEvent { /* ... */ }
```
