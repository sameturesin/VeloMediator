# VMED016: Requests send each other in a circle

Each handler in the circle sends the next request. Unless a condition ends it, the application runs until the stack or the memory is used up. The analyzer sees handlers of one project.

```csharp
// Handler of A sends B, and the handler of B sends A. // VMED016
```

## How to fix it

Move the shared logic to a class that both handlers use.
