# VMED012: Behavior applies to no request

The constraints of the behavior exclude every request that the application and its modules handle, so it never runs. A typical reason is a marker interface that no message implements.

```csharp
public sealed class AuditBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IAuditable { /* ... */ }

m.AddBehavior(typeof(AuditBehavior<,>)); // VMED012: no message implements IAuditable
```

## How to fix it

Correct the constraint or the messages, or remove the behavior.
