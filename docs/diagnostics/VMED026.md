# VMED026: Attribute has no effect

`[Cached]`, `[InvalidatesCache]`, `[Resilience]`, `[RequireFeature]` and `[CircuitBreaker]` only state what should happen. Without the behavior nothing is cached, made invalid, repeated or switched off.

```csharp
[Cached(CacheScope.Everyone)]
public sealed record GetPrices : IQuery<Prices>, ICacheKey // VMED026
{
    public string CacheKey => "";
}

services.AddMediator(m => m.AddModule<ShopModule>());
```

## How to fix it

Add `CachingBehavior<,>`, `ResilienceBehavior<,>`, `FeatureBehavior<,>` or `CircuitBreakerBehavior<,>` from the package VeloMediator.Behaviors, or remove the attribute. `[CircuitBreaker]` has no behavior for stream queries. Your own behavior can say what it honors with `[Honors(typeof(CachedAttribute))]`.

```csharp
services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(CachingBehavior<,>)));
```
