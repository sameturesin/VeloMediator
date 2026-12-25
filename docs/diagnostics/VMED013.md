# VMED013: Sent object is not a request

`Send(object)` exists for messages whose type is only known at run time. A type that declares no response ends up there by accident.

```csharp
public sealed record CancelOrder(int Id);

await sender.Send(new CancelOrder(1)); // VMED013
```

## How to fix it

Declare what kind of message it is.

```csharp
public sealed record CancelOrder(int Id) : ICommand<Unit>;
```
