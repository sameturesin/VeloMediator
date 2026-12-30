# VeloMediator.Behaviors

Ready-made pipeline behaviors for [VeloMediator](https://www.nuget.org/packages/VeloMediator), a source-generated mediator for .NET.

```shell
dotnet add package VeloMediator.Behaviors
```

The message says what it wants, and you choose which behaviors run:

```csharp
[RequirePermission("orders.read")]
[Cached(CacheScope.User, ExpirationSeconds = 60, Tags = ["orders"])]
public sealed record GetOrders(int Page) : IQuery<Result<OrderList>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))
    .AddBehavior(typeof(AuditBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>))      // FluentValidation
    .AddBehavior(typeof(AuthorizationBehavior<,>))
    .AddBehavior(typeof(FeatureBehavior<,>))
    .AddBehavior(typeof(CachingBehavior<,>))         // HybridCache
    .AddBehavior(typeof(CircuitBreakerBehavior<,>))  // leaves a broken service alone
    .AddBehavior(typeof(ResilienceBehavior<,>)));    // timeouts; retries for queries
```

- A permission that no behavior checks does not compile, and neither does a cache in front of the permission check
- The content of messages never reaches the log
- `Result` and `OrderList` are your own types

[Guide to the ready-made behaviors](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/ready-made-behaviors.md)

[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Repository](https://github.com/sameturesin/VeloMediator) ·
[Changelog](https://github.com/sameturesin/VeloMediator/blob/main/CHANGELOG.md)

Apache-2.0
