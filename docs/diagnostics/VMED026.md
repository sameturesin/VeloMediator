# VMED026: Attribute has no effect

`[Cached]`, `[InvalidatesCache]` and `[Resilience]` only state what should happen. Without the behavior nothing is cached, made invalid or repeated.

```csharp
[Cached(CacheScope.Everyone)]
public sealed record GetPrices : IQuery<Prices>, ICacheKey // VMED026
{
    public string CacheKey => "";
}

services.AddMediator(m => m.AddModule<ShopModule>());
```

## How to fix it

Add `CachingBehavior<,>` or `ResilienceBehavior<,>` from the package VeloMediator.Behaviors, or remove the attribute. Your own behavior can say what it honors with `[Honors(typeof(CachedAttribute))]`.

```csharp
services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(CachingBehavior<,>)));
```
