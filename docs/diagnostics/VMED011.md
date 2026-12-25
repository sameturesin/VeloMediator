# VMED011: Module is not added

The application references a project with handlers but does not register them. This is usually forgotten when a new module is added.

```csharp
services.AddMediator(m => m.AddModule<OrdersModule>()); // VMED011: BillingModule is referenced too
```

## How to fix it

Add the module. If this application leaves it out on purpose, or a method in another assembly adds it, suppress the warning at this call.

```csharp
services.AddMediator(m => m.AddModule<OrdersModule>().AddModule<BillingModule>());
```
