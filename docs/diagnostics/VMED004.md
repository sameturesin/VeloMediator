# VMED004: Request declares several responses

A request has one response type. With two, it would not be clear which pipeline a send should use.

```csharp
public sealed record Ambiguous : IRequest<int>, IRequest<string>; // VMED004
```

## How to fix it

Split it into two requests.
