# VMED036: Module names a handler that cannot be registered

`[ModuleHandler]` registers a generic handler for one type. It needs the handler with all its type arguments, and the module must be able to name both.

```csharp
[MediatorModule, ModuleHandler(typeof(Audit<>))] // VMED036: for which type?
public sealed partial class ShopModule;
```

## How to fix it

```csharp
[MediatorModule, ModuleHandler(typeof(Audit<Order>))]
public sealed partial class ShopModule;
```

Remove the attribute for a handler without type parameters: it is registered by itself. A handler of another project must be `public`.
