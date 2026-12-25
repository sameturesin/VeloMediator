# VMED006: Module class is not valid

The generator adds the registration code to the module class.

```csharp
[MediatorModule]
public sealed class OrdersModule; // VMED006: not partial
```

## How to fix it

Declare it like this:

```csharp
[MediatorModule]
public sealed partial class OrdersModule;
```
