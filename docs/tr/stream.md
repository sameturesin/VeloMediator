# Stream

Stream sorgusu kayıtları tek tek döner. Bir milyon satırlık rapor hiçbir zaman tümüyle belleğe alınmaz.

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

- `[EnumeratorCancellation]`, iptalin çağıranın kullanabileceği iki yolda da çalışmasını sağlar.
- Handler'ın kodu ilk kayıt istenince başlar, okuyan durunca biter; ortada durursa da.
- Scope, son kayıt okunana kadar açık kalmalıdır. Web isteğinde öyledir.

`IStreamBehavior<TQuery, T>` bütün akışı görür ve aynı `AddBehavior` ile eklenir. [İngilizce sayfada](../guide/streams.md) kayıt sayan bir örnek var.

Sonraki: [çok projeli çözümler](moduller.md)
