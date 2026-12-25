# VMED029: Cache answers before the permission is checked

The first behavior is the outermost one. When the cache has an answer, everything after it is skipped, and that must not include the permission.

```csharp
services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(CachingBehavior<,>)) // VMED029
    .AddBehavior(typeof(AuthorizationBehavior<,>)));
```

## How to fix it

Change the order.

```csharp
services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(AuthorizationBehavior<,>))
    .AddBehavior(typeof(CachingBehavior<,>)));
```
