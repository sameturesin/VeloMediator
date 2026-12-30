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

## Log ve süre sınırı

`VeloMediator.Behaviors` paketinde stream için de behavior'lar var (log ve süre sınırı 1.0.0-preview.4 ve sonrası):

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(StreamLoggingBehavior<,>))
    .AddBehavior(typeof(StreamAuthorizationBehavior<,>))
    .AddBehavior(typeof(StreamFeatureBehavior<,>))
    .AddBehavior(typeof(StreamTimeoutBehavior<,>)));
```

- **`StreamLoggingBehavior`** sonda tek satır yazar: ad, kayıt sayısı, sonuç ve **handler'ın** harcadığı süre. Okuyanın kayıtlarla uğraştığı süre sayılmaz. Erken duran okuyucu hata değildir.
- **`StreamTimeoutBehavior`** sıradaki kaydı bekleme süresini 30 saniyeyle sınırlar. Yani dışa aktarma bir saat sürebilir ama takılıp kalamaz. Süre dolunca handler iptal edilir ve okuyan `timeout` kodlu bir `RequestFailedException` alır. Süreyi `RequestResilienceOptions.StreamTimeout` ile, tek sorgu için `[Resilience(TimeoutSeconds = 120)]` ile değiştirin.
- Stream yeniden denenmez, çünkü okuyan kayıtların bir kısmını almıştır. Stream sorgusunda `Retries` veya `Pipeline` istisna fırlatır.

## Kendi behavior'ınız

`IStreamBehavior<TQuery, T>` bütün akışı görür ve aynı `AddBehavior` ile eklenir. [İngilizce sayfada](../guide/streams.md) kayıt sayan bir örnek var.

Sonraki: [çok projeli çözümler](moduller.md)
