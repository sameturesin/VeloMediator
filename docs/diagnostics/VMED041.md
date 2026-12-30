# VMED041: Message cannot be a tool

`[AITool]` offers a message to an AI model. Only a query (`IQuery<TResponse>`) can be one. A model may call a tool by mistake, or because a text that it has read told it to. With a query, nothing is changed then.

```csharp
[AITool("Cancels an order.")]
[RequirePermission("orders.cancel")]
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>; // VMED041
```

## How to fix it

Remove the attribute. If the model should prepare a change, offer a query that returns what would happen, and let a person send the command.

For a request that only reads, implement `IQuery<TResponse>` instead of `IRequest<TResponse>`. A stream query cannot be a tool, because a model gets its answer in one piece; write a query with a limit.
