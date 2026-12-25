# VMED007: Project has several modules

A module registers all handlers of its project, so a second one would have nothing to do.

```csharp
[MediatorModule] public sealed partial class OrdersModule;
[MediatorModule] public sealed partial class PaymentsModule; // VMED007
```

## How to fix it

Keep one module, or move the handlers to their own project.
