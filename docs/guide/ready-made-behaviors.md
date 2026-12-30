# Ready-made behaviors

```shell
dotnet add package VeloMediator.Behaviors
```

Add what you need. The first one is the outermost, and this order is right for most applications:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))        // sees everything, also what the others refuse
    .AddBehavior(typeof(AuditBehavior<,>))          // commands only
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(AuthorizationBehavior<,>))  // before the cache, or a stored response would skip it
    .AddBehavior(typeof(FeatureBehavior<,>))        // before the cache, which would answer although the feature is off
    .AddBehavior(typeof(CachingBehavior<,>))        // queries; commands make stored responses invalid
    .AddBehavior(typeof(CircuitBreakerBehavior<,>)) // after the cache, which can still answer, and before the time limits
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

The behavior does not log the exception itself. Whoever handles it does, for example ASP.NET Core. For stream queries there is [`StreamLoggingBehavior<,>`](streams.md#logging-and-time-limits).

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

`VeloMediator.AspNetCore` has two checkers, [one for claims and one for policies](aspnetcore.md#who-sends-the-request) (since 1.0.0-preview.4). For permissions from somewhere else, write one:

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

## Feature switches

Switches a request off while the application runs (since 1.0.0-preview.4): for a new feature that not everybody gets yet, or for one that causes trouble.

```csharp
[RequireFeature("invoices.export")]
public sealed record ExportInvoices(int Year) : IQuery<Result<Report>>;

// Where the switches are is up to you: configuration, a table, or a feature management library.
internal sealed class FeaturesFromConfiguration(IConfiguration configuration) : IFeatureSwitches
{
    public ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken) => new(configuration.GetValue($"Features:{feature}", defaultValue: false));
}

builder.Services.AddSingleton<IFeatureSwitches, FeaturesFromConfiguration>();
```

- While the feature is off, the request fails with the kind `Unavailable` and the code `feature.off`. In ASP.NET Core that is status 503.
- With several attributes, all features must be on. A name that your service does not know is your decision; "off" is the safe answer.
- Add it before `ResilienceBehavior`, which would repeat the query, and before `CachingBehavior`. For stream queries there is `StreamFeatureBehavior<,>`.
- It is not a permission. Whether a caller may do something belongs in `[RequirePermission]`.

## Audit

Records which command ran, who sent it, when, how long it took and how it ended. The content is never in the entry. Queries are not recorded.

With EF Core, the table is ready (since 1.0.0-preview.4, in `VeloMediator.EntityFrameworkCore`, for every relational provider):

```csharp
builder.Services.AddAuditWriter<ShopDb>();                                                  // and AddBehavior(typeof(AuditBehavior<,>))

protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddAuditTable(); // then a migration

var failed = await db.Set<AuditTableEntry>()
    .Where(e => e.UserId == user && e.Outcome == AuditOutcome.Failed)
    .OrderByDescending(e => e.StartedAt).Take(50).ToListAsync(cancellationToken);
```

- Each entry is saved on its own, after the command. So refused and failed commands are recorded too, although their transaction was taken back.
- **A process that dies between the commit and the entry leaves none.** If you must prove every single change, write a history in the transaction of the command as well, for example in the handler of a domain event.
- Nothing is deleted, unless you set `o.KeepAudit = TimeSpan.FromDays(365)` in `AddMediatorDatabase`. The worker for the outbox then cleans up.

To store entries elsewhere, write an `IAuditWriter`:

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
- A change that is not made by a command, for example in a notification handler, needs a call of `cache.InvalidateTagsAsync(["orders"], cancellationToken)` (since 1.0.0-preview.4), an extension of `HybridCache`. Its own `RemoveByTagAsync` may not reach the other servers.
- **With `TransactionBehavior`, the cache waits for the commit**, also when a handler sends another command. Until then, queries inside the transaction go past the cache, so nobody stores data that may be taken back. A transaction of another library can take part with `ICurrentTransaction`. In a transaction that you begin yourself around a command, the cache is cleared too early; call `InvalidateTagsAsync` again after your commit.

What to know before you use it:

- **Do not change a response after you got it.** All callers get the same object. Records with read-only lists are a good choice.
- **Responses must be serializable as JSON**, also without a distributed cache, because HybridCache checks their size. With a distributed cache, JSON must be able to read them again. A result type with a private constructor needs a `JsonConverter`.
- **With several servers and a shared distributed cache**, the others stop using an invalid response within 5 seconds (since 1.0.0-preview.4). In 1.0.0-preview.3 and before, a server could keep it until it expired, whatever `LocalExpirationSeconds` said.
- **With several servers and no distributed cache**, no server hears of the others. `LocalExpirationSeconds`, or else `ExpirationSeconds`, is how long they may answer with the old response.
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

All attempts share one scope, and so one `DbContext`. A limit works only if the handler passes its `CancellationToken` on ([VMED017](../diagnostics/VMED017.md)). If EF Core already retries with `EnableRetryOnFailure`, set `QueryRetries` to 0, or the attempts multiply. For stream queries there is [`StreamTimeoutBehavior<,>`](streams.md#logging-and-time-limits).

## Circuit breaker

When a service is down, every request to it waits until its time limit, and the many attempts keep the service from recovering. A circuit breaker (since 1.1.0) notices that and refuses the next requests at once:

```csharp
[CircuitBreaker("payments")] // the name of what the handler depends on
public sealed record PayOrder(int OrderId) : ICommand<Result<Unit>>;

[CircuitBreaker("payments")] // the same service, so the same circuit
public sealed record GetPaymentStatus(int OrderId) : IQuery<Result<PaymentStatus>>;
```

| Circuit | What happens |
|---|---|
| Closed | Everything runs. If at least 10 requests ended within 30 seconds and half of them failed, the circuit opens |
| Open | For 30 seconds each request fails at once with the kind `Unavailable` and the code `circuit.open`. In ASP.NET Core that is status 503. The handler does not run |
| Half-open | One request goes through as a test. If it works, the circuit closes; if not, it opens again |

```csharp
builder.Services.Configure<RequestCircuitBreakerOptions>(o =>
{
    o.BreakDuration = TimeSpan.FromSeconds(15);                  // for all circuits
    o.For("payments", payments => payments.FailureRatio = 0.25); // for one
});
```

- **What counts as failed:** a timeout, a lost connection, an HTTP status of 500 and above, a database error that the driver calls transient, and a failure of the kind `Unavailable`. A request that is not valid or finds nothing does not count: the service has answered. For exceptions of other libraries, set `ShouldCount`.
- **The order matters.** Before `ResilienceBehavior`, a request that took too long counts, and it counts once with all its retries. After `CachingBehavior`, stored responses are still returned while the circuit is open.
- A request without the attribute is not affected.
- Each server counts for itself, and a restart closes all circuits.
- An opened circuit is logged as an error, with its name and the type of the last error.
- It is not for stream queries.
- To protect one `HttpClient` instead of whole requests, use `AddStandardResilienceHandler` of Microsoft.Extensions.Http.Resilience, which has a circuit breaker too.

## Your own behavior for an attribute

Write a behavior of your own that reads `[Cached]` or one of the others, and say so. The build then knows that the attribute is honored:

```csharp
[Honors(typeof(RequirePermissionAttribute))]
public sealed class MyAuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse> { /* ... */ }
```

Next: [EF Core: transactions, outbox, idempotency](efcore.md)
