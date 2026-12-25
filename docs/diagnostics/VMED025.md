# VMED025: Permission is never checked

`[RequirePermission]` only states a rule. A behavior enforces it. Without one, the message looks protected but is open to everyone. The check looks at the project that calls `AddMediator`, and at every message of the modules it adds. Notifications have no such behavior: check the permission of the command that publishes them.

```csharp
[RequirePermission("orders.cancel")]
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>; // VMED025

services.AddMediator(m => m.AddModule<OrdersModule>());
```

## How to fix it

Add the behavior from the package VeloMediator.Behaviors. If your own behavior does the check, mark it with `[Honors(typeof(RequirePermissionAttribute))]`.

```csharp
services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddBehavior(typeof(AuthorizationBehavior<,>)));
```
