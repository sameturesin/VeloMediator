# VMED035: Repeated commands are not recognized

`IIdempotent` only carries the key. Without the behavior a repeated command runs again, for example a payment.

```csharp
public sealed record Pay(string IdempotencyKey, decimal Amount) : ICommand<Receipt>, IIdempotent; // VMED035

services.AddMediator(m => m.AddModule<ShopModule>());
```

## How to fix it

Add `TransactionBehavior<,>` and after it `IdempotencyBehavior<,>` from the package VeloMediator.EntityFrameworkCore. Your own behavior can say that it does this with `[Honors(typeof(IIdempotent))]`. Only commands can be idempotent; a query changes nothing, so remove the interface there.

```csharp
services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(TransactionBehavior<,>))
    .AddBehavior(typeof(IdempotencyBehavior<,>)));
```
