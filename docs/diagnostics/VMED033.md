# VMED033: Stored message has no permanent name

The name of the class is not stored, because a renamed class would make old messages unreadable, and because a type must never be loaded from text in a database. The package stores the name in the attribute, and it is not inherited.

```csharp
public sealed record OrderPlaced(int Id) : IOutboxMessage; // VMED033
```

## How to fix it

Add a name and never change it. When the content changes in a way that old messages cannot follow, add a new class with the next version, and keep the old one until no old messages are left.

```csharp
[MessageName("orders.order-placed.v1")]
public sealed record OrderPlaced(int Id) : IOutboxMessage;
```
