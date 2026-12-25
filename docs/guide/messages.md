# Messages, handlers and lifetimes

| Message | Handler | Call |
|---|---|---|
| `ICommand<TResponse>`: changes something | `IRequestHandler<TRequest, TResponse>`, exactly one | `sender.Send(...)` |
| `IQuery<TResponse>`: only reads | the same | `sender.Send(...)` |
| `IRequest<TResponse>`: neither; the base of both | the same | `sender.Send(...)` |
| `IStreamQuery<T>`: returns items one by one | `IStreamQueryHandler<TQuery, T>`, exactly one | `sender.Stream(...)` |
| `INotification`: has happened | `INotificationHandler<TNotification>`, any number | `publisher.Publish(...)` |

Messages can be classes, records or structs. Handlers can be `internal`; so can messages that only their own project sends.

A request without a result returns `Unit`:

```csharp
public sealed record CancelOrder(int Id) : ICommand<Unit>;
```

## Your own message interfaces

Most projects always return their own result type. Say so once:

```csharp
public interface ICommand : ICommand<Result>;
public interface IQueryOf<T> : IQuery<Result<T>>;
```

The generator follows inheritance, so a handler for `record CancelOrder(int Id) : ICommand` is found.

## Inject the smallest interface

`ISender` sends, `IPublisher` publishes, `IMediator` does both. A class that injects `ISender` cannot publish by mistake.

## A type that is known only at run time

```csharp
object? response = await sender.Send((object)message, cancellationToken);
await publisher.Publish((object)notification, cancellationToken);
```

## Lifetimes

| Part | Default | Change it with |
|---|---|---|
| Handler | Scoped | `[HandlerLifetime(Lifetime.Singleton)]` on the class |
| Behavior | Transient | the second argument of `AddBehavior` |
| `ISender`, `IPublisher`, `IMediator` | Transient | fixed; it is one small object without state |

Scoped means that a handler may take a `DbContext`. In a web request the scope exists already. In a timer or a console application create one:

```csharp
await using var scope = provider.CreateAsyncScope();
await scope.ServiceProvider.GetRequiredService<ISender>().Send(new CloseDay(), cancellationToken);
```

If you forget it, `Send` throws and says so. It never takes a scoped service from the root provider.

The dependencies of a handler are created when a message for this handler arrives. If a constructor throws, only this message fails, and the next one tries again.

## Cancellation

Pass the token on in every call. [VMED017](../diagnostics/VMED017.md) reports a forgotten one, and a code fix adds it.

Next: [behaviors and failures](behaviors.md)
