# Notifications

A notification says that something has happened. The publisher does not know who listens.

```csharp
public sealed record OrderPlaced(int OrderId) : INotification;

internal sealed class SendReceipt(IMailer mailer) : INotificationHandler<OrderPlaced>
{
    public async ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) =>
        await mailer.SendReceipt(notification.OrderId, cancellationToken);
}

await publisher.Publish(new OrderPlaced(order.Id), cancellationToken);
```

## Four strategies

The notification chooses how its handlers run, so the choice is in one place and not at every call:

```csharp
[NotificationStrategy(PublishStrategy.Parallel)]
public sealed record PricesChanged : INotification;
```

| Strategy | Handlers run | Scope | When one fails |
|---|---|---|---|
| `Sequential` (default) | one after the other | that of the publisher | the rest does not run, `Publish` throws |
| `SequentialContinueOnError` | one after the other | that of the publisher | the rest runs, `Publish` throws an `AggregateException` |
| `Parallel` | at the same time | one for each handler | the rest runs, `Publish` throws an `AggregateException` |
| `Background` | after `Publish` has returned | one for each handler | it is logged |

**Which one?** Keep `Sequential` when the handlers belong to the same transaction: they share the `DbContext` of the publisher. With `Parallel` each handler has a `DbContext` of its own, because one cannot be used by two threads; it therefore does not see changes that were not saved yet.

## Background means: may be lost

`Background` keeps the waiting notifications in memory. **If the process crashes, they are gone.** Use it for work that may be missing now and then, such as warming a cache. An order confirmation is not such work; use the [outbox](efcore.md#outbox).

- The queue holds 1000 notifications. When it is full, `Publish` waits. A handler that publishes from the background never waits for itself: it does the work directly.
- One notification is handled at a time.
- When the host stops, it finishes the queue for at most 30 seconds. What is left is counted in a warning.
- The token of the publisher is not passed on, because a finished web request would cancel the work.
- Without a host, stop the queue yourself before you dispose the provider: `foreach (var s in provider.GetServices<IHostedService>()) await s.StopAsync(ct);`

```csharp
m.ConfigureBackground(o =>
{
    o.Capacity = 5000;
    o.ShutdownTimeout = TimeSpan.FromSeconds(10); // HostOptions.ShutdownTimeout limits it as well
});
```

## Good to know

- Handlers in several projects all run, module after module in the order of `AddModule`, and by name within a module. Do not build on the order between handlers; use one handler if the order matters.
- Only handlers of the **exact** type run. A handler for a base type or interface is reported ([VMED023](../diagnostics/VMED023.md)).
- For something that concerns all notifications, write a behavior. It runs around each handler, in the scope of that handler:

```csharp
public sealed class LogNotification<TNotification>(ILogger<TNotification> logger) : INotificationBehavior<TNotification>
    where TNotification : INotification
{
    public ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        logger.LogInformation("{Notification} is handled", typeof(TNotification).Name);
        return next.Invoke(notification, cancellationToken);
    }
}
```

Next: [streams](streams.md)
