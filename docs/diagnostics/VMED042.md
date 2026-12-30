# VMED042: Tool does not say who may use it

An AI model can call this query, but nothing says who may see its answer. What the query returns goes into the conversation, and to the provider of the model.

```csharp
[AITool("Finds one order by its number.")]
public sealed record GetOrder(int Id) : IQuery<Result<Order>>; // VMED042
```

## How to fix it

State the permission, or state that everybody may see it:

```csharp
[AITool("Finds one order by its number.")]
[RequirePermission("orders.read")]
public sealed record GetOrder(int Id) : IQuery<Result<Order>>;

[AITool("Lists the opening hours.")]
[AllowEveryone]
public sealed record GetOpeningHours : IQuery<OpeningHours>;
```

The permission is the one of the user who talks to the model. `AuthorizationBehavior` checks it, as for every other caller. See [the guide](../guide/ai-tools.md).
