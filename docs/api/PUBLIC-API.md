# Public API

An overview. The exact list is in the `PublicAPI.*.txt` file of each project, and the build fails when it is not current.

## VeloMediator.Abstractions (no dependencies)

```csharp
namespace VeloMediator;

// Messages
public interface IRequest<TResponse>;                          // invariant, see ADR 0003
public interface ICommand<TResponse> : IRequest<TResponse>;
public interface IQuery<TResponse> : IRequest<TResponse>;
public interface IStreamQuery<T>;
public interface INotification;
public readonly struct Unit;                                   // for requests without a response

// Handlers
public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{ ValueTask<TResponse> Handle(TRequest request, CancellationToken cancellationToken); }
public interface IStreamQueryHandler<in TQuery, T> where TQuery : IStreamQuery<T>
{ IAsyncEnumerable<T> Handle(TQuery query, CancellationToken cancellationToken); }
public interface INotificationHandler<in TNotification> where TNotification : INotification
{ ValueTask Handle(TNotification notification, CancellationToken cancellationToken); }

// Behaviors: one shape for all three kinds of message
public interface IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{ ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken); }
public interface IStreamBehavior<TQuery, T> where TQuery : IStreamQuery<T>
{ IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken); }
public interface INotificationBehavior<TNotification> where TNotification : INotification
{ ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken); }

public readonly struct RequestPipeline<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Invoke(TRequest request, CancellationToken cancellationToken);
    public TResponse Fail(Failure failure);     // builds a failed response, or throws RequestFailedException
    public static RequestPipeline<TRequest, TResponse> From(Func<TRequest, CancellationToken, ValueTask<TResponse>> next, Func<Failure, TResponse>? fail = null); // for unit tests
}

// Senders
public interface ISender
{
    ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
    ValueTask<object?> Send(object request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default);
}
public interface IPublisher
{
    ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification;
    ValueTask Publish(object notification, CancellationToken cancellationToken = default);
}
public interface IMediator : ISender, IPublisher;

// Failure without exceptions; the project keeps its own Result type
public interface IFailureResult<TSelf> where TSelf : IFailureResult<TSelf> { static abstract TSelf FromFailure(Failure failure); }
public sealed record Failure(FailureKind Kind, string Code, string Message, IReadOnlyList<FailureDetail>? Details = null);
public sealed record FailureDetail(string? Member, string Code, string Message);
public enum FailureKind { Unexpected, Validation, Unauthorized, Forbidden, NotFound, Conflict, Unavailable }
public class RequestFailedException : Exception { public Failure Failure { get; } }

// Declarations
[HandlerLifetime(Lifetime.Singleton)]                         // enum of our own: this package has no dependencies
[NotificationStrategy(PublishStrategy.Parallel)]              // Sequential (default), SequentialContinueOnError, Parallel, Background
```

## VeloMediator (runtime, generator and analyzer)

```csharp
[MediatorModule] public sealed partial class OrdersModule;    // one per project that has handlers
[ModuleBehavior(typeof(AuditBehavior<,>))]                    // only for constrained behaviors on internal messages
[ModuleHandler(typeof(WriteHistory<Invoice>))]                // only for a generic handler and a type that its own project does not know

services.AddMediator(m =>
{
    m.AddModule<OrdersModule>();
    m.AddBehavior(typeof(LoggingBehavior<,>));                // order of calls = order of execution, outermost first; transient
    m.AddBehavior(typeof(CacheClockBehavior<,>), ServiceLifetime.Singleton);
    m.AddBehavior(typeof(LoggingStreamBehavior<,>));          // behaviors for streams and notifications too
    m.AddBehavior(typeof(LoggingNotificationBehavior<>));
    m.ConfigureBackground(o => { o.Capacity = 1000; o.ShutdownTimeout = TimeSpan.FromSeconds(30); });
});
```

Telemetry names: `ActivitySource` and `Meter` are both called `VeloMediator`. Tags carry the message type name, kind and outcome, never message content.

MSBuild properties: `VeloMediatorInterceptors` (on in optimized builds), `VeloMediatorMessageMap` and `VeloMediatorMessageMapFolder` (off).

## VeloMediator.Testing

```csharp
var mediator = new FakeMediator();                             // an IMediator with canned responses; it is a MessageLog
mediator.Setup((GetOrder query) => new Order(query.Id));       // also with a token, and async
mediator.SetupStream((ExportOrders query) => rows);
mediator.ShouldHaveSent<GetOrder>(q => q.Id == id);            // ShouldNotHaveSent, ShouldHavePublished, ShouldNotHavePublished

services.RecordMessages();                                     // after AddMediator; adds a MessageRecorder, which is a MessageLog
await provider.SendInScope(new PlaceOrder("keyboard"));        // PublishInScope, StreamInScope
```

## Policies on messages (VeloMediator.Abstractions)

```csharp
[RequirePermission("orders.read")]                             // several: all are needed. [AllowEveryone] says that none is
[RequireFeature("orders.export")]                              // several: all must be on
[Cached(CacheScope.User, ExpirationSeconds = 60, LocalExpirationSeconds = 10, Tags = ["orders"])]
[InvalidatesCache("orders")]                                   // on a command
[Resilience(TimeoutSeconds = 5, Retries = 1)]                  // or Pipeline = "name"
[CircuitBreaker("payments")]                                   // requests with the same name share a circuit
[AITool("Finds one order.", Name = "find_order")]              // on a query, for VeloMediator.AI
[Honors(typeof(CachedAttribute))]                              // on a behavior: this attribute works here

public interface ICacheKey   { string CacheKey { get; } }
public interface ICacheTags  { IEnumerable<string> CacheTags { get; } }
public interface IHasFailure { Failure? Failure { get; } }     // on your result type
```

## VeloMediator.Behaviors

`LoggingBehavior`, `AuditBehavior`, `ValidationBehavior`, `AuthorizationBehavior`, `StreamLoggingBehavior`, `StreamTimeoutBehavior`, `StreamAuthorizationBehavior`, `FeatureBehavior`, `StreamFeatureBehavior`, `CachingBehavior`, `ResilienceBehavior`, `CircuitBreakerBehavior`, and the options `RequestLoggingOptions`, `RequestResilienceOptions` and `RequestCircuitBreakerOptions`. You implement:

```csharp
public interface IRequestUser       { string? UserId { get; } string? GroupId { get; } }
public interface IPermissionChecker { ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken); }
public interface IFeatureSwitches   { ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken); }
public interface IAuditWriter       { ValueTask Write(AuditEntry entry, CancellationToken cancellationToken); }

// Optional: an IRequestUser that the outbox can fill
public interface IRestorableRequestUser : IRequestUser { void Restore(string? userId, string? groupId); }
```

`cache.InvalidateTagsAsync(tags)` extends `HybridCache`: for a change that no command makes.

## VeloMediator.AspNetCore

```csharp
services.AddMediatorProblemDetails();                          // for a RequestFailedException that nobody caught
result.ToHttpResult(r => TypedResults.Ok(r.Value));            // also failure.ToHttpResult()
result.ToActionResult(r => Ok(r.Value));                       // also failure.ToActionResult()
failure.ToProblemDetails(422);
services.AddHttpRequestUser(o => o.GroupIdClaim = "tenant");   // IRequestUser from the claims
services.AddClaimPermissions();                                // IPermissionChecker; or AddPolicyPermissions()
```

## VeloMediator.EntityFrameworkCore

```csharp
services.AddMediatorDatabase<ShopDb>(o => o.MaxAttempts = 20); // in addition to AddDbContext
modelBuilder.AddMediatorTables();                              // outbox, inbox, idempotent commands, a sequence
m.AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(IdempotencyBehavior<,>));
Guid id = db.AddToOutbox(message);
Guid id2 = db.AddToOutbox(message, deliverAt);                  // not before this time
await db.CancelOutboxMessageAsync(id, cancellationToken);
await db.RetryOutboxMessageAsync(id, cancellationToken);       // or RetryAllOutboxMessagesAsync(name)
OutboxStatus status = await db.GetOutboxStatusAsync(cancellationToken);
await services.DeliverOutboxAsync(until, cancellationToken);   // without a worker, and in tests

modelBuilder.AddRecurringCommandTable();                       // only for recurring commands
services.AddRecurringCommand("shop.clean-up", "0 2 * * *", at => new CleanUp(at), o => o.UserId = "system");
await db.RunRecurringCommandNowAsync("shop.clean-up", cancellationToken);
modelBuilder.AddAuditTable();                                  // only for AuditBehavior
services.AddAuditWriter<ShopDb>();

// In VeloMediator.Abstractions, so that a domain project needs nothing else:
public interface IDomainEvent : INotification;                 // handled inside the transaction
public interface IOutboxMessage : INotification;               // stored, then handled after the commit; needs [MessageName]
public interface IOrderedMessage : IOutboxMessage { string OrderingKey { get; } } // one after the other
public interface ICurrentTransaction { bool IsOpen { get; } void AfterCommit(Func<Task> action); }
public interface IHasDomainEvents { IReadOnlyCollection<INotification> DomainEvents { get; } void ClearDomainEvents(); }
public interface IIdempotent { string IdempotencyKey { get; } }
```

## VeloMediator.AI

```csharp
services.AddMediatorTools(o => o.SelectResponse = r => r is Result<Order> x ? x.Value : r);
IReadOnlyList<AIFunction> tools = scope.ServiceProvider.GetMediatorTools(); // the queries with [AITool]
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
