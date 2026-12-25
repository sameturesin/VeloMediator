# Streams

A stream query returns its items one by one. A report with a million rows never has to be in memory as a whole.

```csharp
public sealed record ExportOrders(int Year) : IStreamQuery<OrderRow>;

internal sealed class ExportOrdersHandler(ShopDbContext db) : IStreamQueryHandler<ExportOrders, OrderRow>
{
    public async IAsyncEnumerable<OrderRow> Handle(
        ExportOrders query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var orders = db.Orders.Where(o => o.Year == query.Year).AsNoTracking().AsAsyncEnumerable();
        await foreach (var order in orders.WithCancellation(cancellationToken))
        {
            yield return new OrderRow(order.Id, order.Total);
        }
    }
}

await foreach (var row in sender.Stream(new ExportOrders(2026), cancellationToken))
{
    await writer.WriteLineAsync($"{row.Id};{row.Total}");
}
```

- `[EnumeratorCancellation]` makes the token work in both places where a caller can pass one.
- The code of the handler starts with the first item and ends when the reader stops, also in the middle.
- The scope must live until the last item was read. In a web request it does.

A behavior sees the whole stream:

```csharp
public sealed class CountItems<TQuery, T>(ILogger<TQuery> logger) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    public async IAsyncEnumerable<T> Handle(
        TQuery query, StreamPipeline<TQuery, T> next, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var item in next.Invoke(query, cancellationToken))
        {
            count++;
            yield return item;
        }

        logger.LogInformation("{Query} returned {Count} items", typeof(TQuery).Name, count);
    }
}
```

Next: [several projects](modules.md)
