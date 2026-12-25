# VMED030: Command does not say who may use it

Off by default. Turn it on when every command of your application must state its permission, so that a forgotten one is noticed during the build:

```ini
# .editorconfig
[*.cs]
dotnet_diagnostic.VMED030.severity = error
```

```csharp
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>; // VMED030
```

## How to fix it

State the permission, or state that none is needed.

```csharp
[RequirePermission("orders.cancel")]
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>;

[AllowEveryone]
public sealed record SignIn(string Name, string Password) : ICommand<Result<Session>>;
```
