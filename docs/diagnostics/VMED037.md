# VMED037: Generic handler has no types here

A public generic handler is not registered in its own project, because no type that this project can see fulfills its constraints, or because it has none. That is fine in a shared project whose types are elsewhere. It is only a hint, because the project cannot know whether another one uses the handler.

```csharp
// In a shared project without entities
public sealed class Audit<T> : INotificationHandler<EntityCreated<T>> where T : IEntity { /* ... */ } // VMED037
```

## How to fix it

Each module with such types names the handler:

```csharp
[MediatorModule, ModuleHandler(typeof(Audit<Invoice>))]
public sealed partial class BillingModule;
```
