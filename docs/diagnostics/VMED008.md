# VMED008: Behavior must be a typeof literal

The generator reads the argument while your project compiles. It cannot follow a variable or a method call.

```csharp
var type = typeof(LoggingBehavior<,>);
m.AddBehavior(type); // VMED008
```

## How to fix it

Write the literal in the call.

```csharp
m.AddBehavior(typeof(LoggingBehavior<,>));
```
