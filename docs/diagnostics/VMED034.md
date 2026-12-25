# VMED034: Outbox message is published directly

The promise of an outbox message is that it is delivered if, and only if, the data was saved. A direct call to `Publish` skips the outbox: the handlers run before the commit, and a crash loses the message.

```csharp
await publisher.Publish(new OrderPlaced(order.Id), cancellationToken); // VMED034
```

## How to fix it

Store it together with the data.

```csharp
db.AddToOutbox(new OrderPlaced(order.Id));
await db.SaveChangesAsync(cancellationToken);
```
