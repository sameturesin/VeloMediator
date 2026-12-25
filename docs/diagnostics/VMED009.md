# VMED009: Behavior has an unsupported shape

The generator closes a behavior over each request and its response, in that order.

```csharp
public sealed class Logging<TRequest> : IPipelineBehavior<TRequest, Result> /* ... */; // VMED009
```

## How to fix it

Use two type parameters. Limit the behavior with constraints instead.

```csharp
public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse> { /* ... */ }
```
