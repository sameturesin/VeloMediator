# VMED028: Cache key leaves out a property

A property that is missing in the key is the usual reason for wrong data from a cache.

```csharp
[Cached(CacheScope.Everyone)]
public sealed record GetPrices(int Page, string Currency) : IQuery<Prices>, ICacheKey
{
    public string CacheKey => $"{Page}"; // VMED028: Currency
}
```

## How to fix it

Add the property to the key. If it really does not change the response, suppress the warning at the type and say why.

```csharp
public string CacheKey => $"{Page}|{Currency}";
```
