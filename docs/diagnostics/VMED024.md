# VMED024: Message is of several kinds

A request has one handler and an answer, a stream query has one handler and many items, and a notification has any number of handlers and no answer. The mediator could not know which one is meant.

```csharp
public sealed record PlaceOrder(int Id) : ICommand<int>, INotification; // VMED024
```

## How to fix it

Use two types. Often the command does the work and its handler publishes the notification.

```csharp
public sealed record PlaceOrder(int Id) : ICommand<int>;
public sealed record OrderPlaced(int Id) : INotification;
```
