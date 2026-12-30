# Ready-made behaviors

```shell
dotnet add package VeloMediator.Behaviors --prerelease
```

Add what you need. The first one is the outermost, and this order is right for most applications:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))        // sees everything, also what the others refuse
    .AddBehavior(typeof(AuditBehavior<,>))          // commands only
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(AuthorizationBehavior<,>))  // before the cache, or a stored response would skip it
    .AddBehavior(typeof(CachingBehavior<,>))        // queries; commands make stored responses invalid
    .AddBehavior(typeof(ResilienceBehavior<,>)));   // closest to the handler
```

The attributes on messages are in `VeloMediator.Abstractions`, so a project with messages needs no other package. An attribute without its behavior is a build error for permissions ([VMED025](../diagnostics/VMED025.md)) and a warning for the rest ([VMED026](../diagnostics/VMED026.md)).

Your result type should implement `IHasFailure` as well as `IFailureResult<TSelf>`, so that the behaviors can see a failure. The compiler reminds you ([VMED031](../diagnostics/VMED031.md)).

## Logging

Writes the name, the time and the outcome of each request. The content of messages and the texts of failures and exceptions are never logged, because they often repeat what a user typed.

| Outcome | Level |
|---|---|
| Succeeded, or canceled by the caller | Information |
| Slower than the limit | Warning |
| Failed as `Unavailable` or `Unexpected` | Warning |
| Failed in another way, for example not valid | Information |
| Threw an exception | Error |

```csharp
builder.Services.Configure<RequestLoggingOptions>(o => o.SlowThreshold = TimeSpan.FromMilliseconds(500)); // default: 1 second
```

The behavior does not log the exception itself. Whoever handles it does, for example ASP.NET Core.

## Validation

Runs all [FluentValidation](https://docs.fluentvalidation.net) validators of a request, one after the other, because they may share a `DbContext`. A request without a validator is valid. Only rules with the severity `Error` stop a request.

```csharp
internal sealed class PlaceOrderValidator : AbstractValidator<PlaceOrder>
{
    public PlaceOrderValidator() => RuleFor(o => o.Product).NotEmpty();
}

builder.Services.AddScoped<IValidator<PlaceOrder>, PlaceOrderValidator>();
```

The failure has the kind `Validation`, the code `validation`, and one detail for each problem.

## Authorization

The message states the permission, an `IPermissionChecker` decides:

```csharp
[RequirePermission("orders.cancel")] // several attributes: all are needed
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>;
```

`VeloMediator.AspNetCore` has two checkers, [one for claims and one for policies](aspnetcore.md#who-sends-the-request) (after 1.0.0-preview.3). For permissions from somewhere else, write one:

```csharp
internal sealed class StoredPermissions(IRequestUser user, PermissionStore store) : IPermissionChecker
{
    public async ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
        => user.UserId is not { } id ? PermissionResult.NotSignedIn
            : await store.Has(id, permission, cancellationToken) ? PermissionResult.Granted
            : PermissionResult.Denied;
}

builder.Services.AddScoped<IPermissionChecker, StoredPermissions>();
```

The checker gets the request too, so it can ask whether this order belongs to this user. For stream queries add `StreamAuthorizationBehavior<,>`.

To make every command state who may use it, turn on [VMED030](../diagnostics/VMED030.md). A command without `[RequirePermission]` or `[AllowEveryone]` is then reported.

## Audit

Records which command ran, who sent it, when, how long it took and how it ended. The content is never in the entry. Queries are not recorded.

```csharp
internal sealed class AuditTable(IDbContextFactory<AuditDbContext> databases) : IAuditWriter
{
    public async ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        db.Add(new AuditRow { Command = entry.Command, UserId = entry.UserId, StartedAt = entry.StartedAt, Outcome = entry.Outcome, Reason = entry.Reason });
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

- Use a `DbContext` of its own, as above. With the one of the handler, the entry of a failed command could save the half-finished work of that command.
- `IRequestUser` says who the user is. Caching uses it too. In a web application, [`AddHttpRequestUser`](aspnetcore.md#who-sends-the-request) registers it; elsewhere you implement it once.
- If the entry cannot be written, the command keeps its result, because it has already happened. The entry goes to the error log instead.

## Caching

Only queries are cached, in the [HybridCache](https://learn.microsoft.com/aspnet/core/performance/caching/hybrid) of .NET: in memory, and in Redis or another distributed cache if you register one.

```csharp
[Cached(CacheScope.User, ExpirationSeconds = 300, Tags = ["orders"])]
public sealed record GetOrders(int Page) : IQuery<Result<OrderList>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

[InvalidatesCache("orders")]
public sealed record PlaceOrder(string Product) : ICommand<Result<int>>;

builder.Services.AddHybridCache();
```

- **The scope has no default.** `[Cached]` alone does not compile. You always decide whether a response is the same for `Everyone`, for one `User`, or for one `Group`, such as a tenant or a department.
- The type of the query and the user are part of the key; you write the rest. A property that you forget is reported ([VMED028](../diagnostics/VMED028.md)).
- If nobody is signed in, or the user has no group, the query runs without the cache.
- Failures are not stored.
- Several callers that ask the same at the same time share one run of the handler.
- A command makes responses invalid only if it succeeds. For tags that depend on the message, such as `order:7`, implement `ICacheTags` on both.
- A change that is not made by a command, for example in a notification handler, needs a call of `HybridCache.RemoveByTagAsync`.

What to know before you use it:

- **Do not change a response after you got it.** All callers get the same object. Records with read-only lists are a good choice.
- **Responses must be serializable as JSON**, also without a distributed cache, because HybridCache checks their size. With a distributed cache, JSON must be able to read them again. A result type with a private constructor needs a `JsonConverter`.
- **With several servers**, the others keep a response in their own memory after a command made it invalid, until `LocalExpirationSeconds` is over. Choose a short time where that matters.
- **Native AOT** needs a JSON context for the stored type:

```csharp
builder.Services.AddKeyedSingleton<JsonSerializerOptions>(typeof(IHybridCacheSerializer<>), CacheJson.Default.Options);

[JsonSerializable(typeof(CachedResponse<Result<OrderList>>))]
internal sealed partial class CacheJson : JsonSerializerContext;
```

## Timeouts and retries

- Every request gets a time limit of 30 seconds, including its retries. Then it fails with the kind `Unavailable` and the code `timeout`.
- **Queries** are repeated up to 2 times after an error that may pass: a timeout, a lost connection, a database error that the driver calls transient, or a failure of the kind `Unavailable`.
- **Commands are never repeated** unless you say so. The first attempt may have worked, although its answer was lost.

```csharp
[Resilience(TimeoutSeconds = 5, Retries = 0)]
public sealed record SearchProducts(string Text) : IQuery<Result<ProductList>>;

[Resilience(Retries = 3)] // safe, because setting the same address twice changes nothing
public sealed record SetAddress(int OrderId, string Address) : ICommand<Result<Unit>>;

[Resilience(Pipeline = "warehouse")] // a pipeline that you registered with AddResiliencePipeline
public sealed record ReserveStock(string Product) : ICommand<Result<Unit>>;

builder.Services.Configure<RequestResilienceOptions>(o => o.QueryRetries = 1);
```

All attempts share one scope, and so one `DbContext`. A limit works only if the handler passes its `CancellationToken` on ([VMED017](../diagnostics/VMED017.md)). If EF Core already retries with `EnableRetryOnFailure`, set `QueryRetries` to 0, or the attempts multiply.

## Your own behavior for an attribute

Write a behavior of your own that reads `[Cached]` or one of the others, and say so. The build then knows that the attribute is honored:

```csharp
[Honors(typeof(RequirePermissionAttribute))]
public sealed class MyAuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse> { /* ... */ }
```

Next: [EF Core: transactions, outbox, idempotency](efcore.md)
