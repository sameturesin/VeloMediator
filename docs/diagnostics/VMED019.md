# VMED019: Request is never sent

Probably left over. Reported only when nobody else can send it: for internal requests, and for all requests of an application. Nothing is reported when the project also sends messages whose type is not known at compile time.

```csharp
internal sealed record GetOldOrder(int Id) : IQuery<Order>; // VMED019
```

## How to fix it

Delete the request and its handler, or ignore the hint.
