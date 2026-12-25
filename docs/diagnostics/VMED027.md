# VMED027: Message cannot be cached

Only queries are cached: a command must run every time, and a stream has no single response. The key must be written by hand, because only you know which properties change the answer.

```csharp
[Cached(CacheScope.User)]
public sealed record GetOrders(int Page) : IQuery<Orders>; // VMED027
```

## How to fix it

Implement `ICacheKey`. The type of the query and the user are added by the behavior.

```csharp
[Cached(CacheScope.User)]
public sealed record GetOrders(int Page) : IQuery<Orders>, ICacheKey
{
    public string CacheKey => $"{Page}";
}
```
