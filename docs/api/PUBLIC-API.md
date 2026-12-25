# Public API draft

Signatures marked (P) are implemented; the exact list is in the `PublicAPI.*.txt` file of each project. The others are designs.

## VeloMediator.Abstractions (no dependencies)

```csharp
namespace VeloMediator;

// Messages
public interface IRequest<TResponse>;                          // (P) invariant, see ADR 0003
public interface ICommand<TResponse> : IRequest<TResponse>;    // (P)
public interface IQuery<TResponse> : IRequest<TResponse>;      // (P)
public interface IStreamQuery<T>;
public interface INotification;
public readonly struct Unit;                                   // (P) for requests without a response

// Handlers
public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>              // (P)
{ ValueTask<TResponse> Handle(TRequest request, CancellationToken cancellationToken); }
public interface IStreamQueryHandler<in TQuery, T> where TQuery : IStreamQuery<T>
{ IAsyncEnumerable<T> Handle(TQuery query, CancellationToken cancellationToken); }
public interface INotificationHandler<in TNotification> where TNotification : INotification
{ ValueTask Handle(TNotification notification, CancellationToken cancellationToken); }

// Behaviors: one shape for all three kinds of message
public interface IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>               // (P)
{ ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken); }
public interface IStreamBehavior<TQuery, T> where TQuery : IStreamQuery<T>
{ IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken); }
public interface INotificationBehavior<TNotification> where TNotification : INotification
{ ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken); }

public readonly struct RequestPipeline<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Invoke(TRequest request, CancellationToken cancellationToken);             // (P)
    public TResponse Fail(Failure failure);     // (P) builds a failed response, or throws RequestFailedException
    public static RequestPipeline<TRequest, TResponse> From(Func<TRequest, CancellationToken, ValueTask<TResponse>> next, Func<Failure, TResponse>? fail = null); // (P) for unit tests
}

// Senders
public interface ISender
{
    ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default); // (P)
    ValueTask<object?> Send(object request, CancellationToken cancellationToken = default);                           // (P)
    IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default);
}
public interface IPublisher
{
    ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification;
    ValueTask Publish(object notification, CancellationToken cancellationToken = default);
}
public interface IMediator : ISender, IPublisher;

// (P) Failure without exceptions; the project keeps its own Result type
public interface IFailureResult<TSelf> where TSelf : IFailureResult<TSelf> { static abstract TSelf FromFailure(Failure failure); }
public sealed record Failure(FailureKind Kind, string Code, string Message, IReadOnlyList<FailureDetail>? Details = null);
public sealed record FailureDetail(string? Member, string Code, string Message);
public enum FailureKind { Unexpected, Validation, Unauthorized, Forbidden, NotFound, Conflict, Unavailable }
public class RequestFailedException : Exception { public Failure Failure { get; } }

// Declarations
[HandlerLifetime(Lifetime.Singleton)]                         // (P) enum of our own: this package has no dependencies
[NotificationStrategy(PublishStrategy.Parallel)]              // Sequential (default), SequentialContinueOnError, Parallel, Background
```

## VeloMediator (runtime, generator and analyzer)

```csharp
[MediatorModule] public sealed partial class OrdersModule;    // (P) one per project that has handlers
[ModuleBehavior(typeof(AuditBehavior<,>))]                    // (P) only for constrained behaviors on internal messages

services.AddMediator(m =>                                     // (P)
{
    m.AddModule<OrdersModule>();                              // (P)
    m.AddBehavior(typeof(LoggingBehavior<,>));                // (P) order of calls = order of execution, outermost first; transient
    m.AddBehavior(typeof(CacheClockBehavior<,>), ServiceLifetime.Singleton);
    m.AddStreamBehavior(typeof(LoggingStreamBehavior<,>));
    m.AddNotificationBehavior(typeof(LoggingNotificationBehavior<>));
    m.Background(o => { o.Capacity = 1000; o.ShutdownTimeout = TimeSpan.FromSeconds(30); });
});
```

Telemetry names: `ActivitySource` and `Meter` are both called `VeloMediator`. Tags carry the message type name, kind and outcome, never message content.

## VeloMediator.Testing

```csharp
var mediator = new FakeMediator();
mediator.Setup<GetOrderQuery, Result<OrderDto>>((query, ct) => ValueTask.FromResult(expected));
mediator.ShouldHaveSent<GetOrderQuery>(q => q.Id == id);

await using var host = PipelineHost.For<GetOrderHandler>(services => ..., m => m.AddBehavior(typeof(LoggingBehavior<,>)));
```

## Differences that a MediatR user will notice

| MediatR | VeloMediator |
|---|---|
| `Task<T> Handle` | `ValueTask<T> Handle` |
| `await next()` | `await next.Invoke(request, ct)` |
| Assembly scanning | `[MediatorModule]` and `AddModule<T>()` |
| `IRequest` without a response | `IRequest<Unit>`, or the project's own `ICommand : ICommand<Result>` |
| Transient handlers | Scoped handlers |
| Handlers for a base notification type | Not in v1: exact type only. Use a notification behavior for cross-cutting work |
