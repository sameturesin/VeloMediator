# VMED005: Handler cannot be registered

Generated code registers the handler, so it must be able to name it. Generic handlers, `private` nested classes and `file` classes are not supported.

```csharp
public static class Orders
{
    private sealed class Handler : IRequestHandler<GetOrder, Order> { /* ... */ } // VMED005
}
```

## How to fix it

Make the class `internal`, or replace the generic handler with one class for each request.
