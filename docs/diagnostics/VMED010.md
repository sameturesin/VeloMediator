# VMED010: Handlers without a module

The module class is what registers the handlers of a project. Without one, sending the request throws at run time.

```csharp
internal sealed class GetOrderHandler : IRequestHandler<GetOrder, Order> { /* ... */ } // VMED010: no module in this project
```

## How to fix it

Add one class to the project, and pass it to `AddModule` in the application.

```csharp
[MediatorModule]
public sealed partial class OrdersModule;
```
