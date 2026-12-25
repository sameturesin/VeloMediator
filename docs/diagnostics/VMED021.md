# VMED021: Published object is not a notification

`Publish(object)` exists for notifications whose type is only known at run time. A type that is something else ends up there by accident.

```csharp
public sealed record OrderPlaced(int Id);

await publisher.Publish(new OrderPlaced(1)); // VMED021
```

## How to fix it

Declare the type as a notification. If it is a command or a query, call `Send`.

```csharp
public sealed record OrderPlaced(int Id) : INotification;
```
