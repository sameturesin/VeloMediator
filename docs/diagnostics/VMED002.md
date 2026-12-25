# VMED002: Request has several handlers

A request goes to exactly one handler. With two, the choice would be arbitrary.

```csharp
internal sealed class HandlerA : IRequestHandler<GetOrder, Order> { /* ... */ }
internal sealed class HandlerB : IRequestHandler<GetOrder, Order> { /* ... */ } // VMED002
```

## How to fix it

Keep one handler.
