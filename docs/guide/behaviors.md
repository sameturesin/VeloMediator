# Behaviors and failures

A behavior is code around a handler: logging, validation, a transaction. Write it once and register it once. The common ones are [ready-made](ready-made-behaviors.md).

```csharp
public sealed class TransactionBehavior<TRequest, TResponse>(ShopDbContext db) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    public async ValueTask<TResponse> Handle(
        TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var response = await next.Invoke(request, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return response;
    }
}
```

- `next.Invoke` runs the rest of the pipeline. Return without calling it, and the handler is not even created.
- `next` may be invoked again, so a behavior can retry.
- The constraint decides where the behavior runs. `ICommand<TResponse>` means commands only.

## Order

The first behavior added is the outermost:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))      // sees everything, also the failures of the next one
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(TransactionBehavior<,>)));
```

The argument must be a `typeof` literal, because the generator reads it at compile time.

## Which messages

| Constraint | Runs for |
|---|---|
| `where TRequest : IRequest<TResponse>` | every request |
| `where TRequest : ICommand<TResponse>` | commands |
| `where TRequest : IQuery<TResponse>` | queries |
| `where TRequest : IRequest<TResponse>, IAuditable` | requests with your own interface |
| `class X<TRequest, T> : IPipelineBehavior<TRequest, Result<T>>` | requests that return your `Result<T>` |

A behavior that fits no message at all is reported ([VMED012](../diagnostics/VMED012.md)).

Notifications have `INotificationBehavior<TNotification>` and streams have `IStreamBehavior<TQuery, T>`. They are added with the same `AddBehavior`.

## Failing without exceptions

An invalid input is not exceptional. If your handlers return a result type of your own, implement two small interfaces on it. `IFailureResult` lets a behavior create a failure, `IHasFailure` lets it see one:

```csharp
public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    private Result(T? value, Failure? failure) => (Value, Failure) = (value, failure);

    public T? Value { get; }
    public Failure? Failure { get; }

    public static implicit operator Result<T>(T value) => new(value, null);
    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new(default, failure);
}
```

Now a behavior can answer any request, without knowing its response type and without reflection:

```csharp
return next.Fail(new Failure(FailureKind.Validation, "name.missing", "The name is missing."));
```

For a response type without `IFailureResult`, `Fail` throws a `RequestFailedException` with the same failure. Validation still works; it is only more expensive.

Logging, validation, authorization, audit, caching and retries are already written: [ready-made behaviors](ready-made-behaviors.md)
