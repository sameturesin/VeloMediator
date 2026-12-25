# VMED032: Domain event leaves its transaction

The handlers of a domain event use the `DbContext` and the transaction of the command. A `DbContext` does one thing at a time, so they cannot run in parallel, and in the background the transaction is already over.

```csharp
[NotificationStrategy(PublishStrategy.Background)]
public sealed record OrderPlaced(int Id) : IDomainEvent; // VMED032
```

## How to fix it

Remove the strategy. If the handlers may run after the commit, use the outbox instead.

```csharp
[MessageName("orders.order-placed.v1")]
public sealed record OrderPlaced(int Id) : IOutboxMessage;
```
