# VMED020: Behavior cannot reach an internal request

The behavior has a constraint of its own, so the generator must write code that names each request. The application cannot name internal requests of a module. Skipping them silently would mean, for example, a missing authorization check. Behaviors without constraints, or limited only by `ICommand<TResponse>` or `IQuery<TResponse>`, do not need this.

```csharp
// In the application:
m.AddBehavior(typeof(AuditBehavior<,>)); // VMED020: where TRequest : IAuditable
```

## How to fix it

Declare the behavior on the module. The application still decides whether it runs. The behavior must be in a project that the module references. Making the request public works too.

```csharp
[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
public sealed partial class OrdersModule;
```
