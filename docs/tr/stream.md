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

## Tarayıcıya canlı gönderme: server-sent events

Tarayıcı, stream'in kayıtlarını sıradan bir HTTP isteği üzerinden geldikçe alabilir. Biçimi ASP.NET Core 10 yazar, başka paket gerekmez:

```csharp
public sealed record WatchOrders(int? AfterId) : IStreamQuery<OrderDto>; // handler yeni siparişleri döner ve hiç bitmez

app.MapGet("/orders/live", (
    [FromHeader(Name = "Last-Event-ID")] int? lastId, ISender sender, HttpContext http, IHostApplicationLifetime application) =>
{
    http.Response.RegisterForDispose(application.ApplicationStopping.Register(http.Abort));
    return TypedResults.ServerSentEvents(sender.Stream(new WatchOrders(lastId), http.RequestAborted)
        .Select(o => new SseItem<OrderDto>(o, "order") { EventId = $"{o.Id}" }));
});
```

```js
const source = new EventSource("/orders/live");
source.addEventListener("order", e => show(JSON.parse(e.data)));
```

Clean Architecture örneğinde hepsi var: [handler](../../samples/CleanArchitecture/Orders/Application/WatchOrders.cs), aynı uç noktanın [controller](../../samples/CleanArchitecture/Api/Controllers/OrdersController.cs) hâli ve [sayfa](../../samples/CleanArchitecture/Api/wwwroot/live.html). Örneği çalıştırın, `/live.html` sayfasını açın ve bir sipariş verin.

- **Tarayıcı kendiliğinden yeniden bağlanır** ve son `EventId` değerini `Last-Event-ID` başlığında gönderir. Oradan devam eden handler hiçbir şey kaçırmaz. `EventId` yoksa her şey baştan başlar.
- **Stream bittiğinde de yeniden bağlanır.** Sonu olan bir stream'de `done` gibi kendi adı olan son bir olay gönderin ve orada `source.close()` çağırın.
- **`ApplicationStopping` satırını unutmayın.** Yoksa açık kalan her sayfa, sunucunun kapanmasını süre sınırına kadar geciktirir.
- Eksik izin gibi ilk olaydan önceki bir hata, [`AddMediatorProblemDetails`](aspnetcore.md) kullanıyorsanız kendi durum koduyla normal bir yanıttır; `EventSource` o zaman yeniden denemez. İlk olaydan sonra ise bağlantı kopar ve tarayıcı yeniden bağlanır.
- `StreamTimeoutBehavior`, 30 saniye sessiz kalan stream'i bitirir. Canlı stream'e daha uzun süre verin: `[Resilience(TimeoutSeconds = 86400)]`.
- `EventSource`, `Authorization` başlığı gönderemez. Oturum bilgisi çerezde olmalıdır.
- Örnekteki handler, açık her sayfa için veritabanına saniyede bir sorar. Bu basittir ve birden çok sunucuyla çalışır. Okuyan çoksa tek bir okuyucu sorsun, sonucu paylaştırın.
- En büyük numaradan devam etmek, numaralar sırayla görünür oluyorsa güvenlidir. Aynı anda birden çok transaction'ın yazdığı veritabanlarında küçük bir numara daha sonra commit edilebilir ve kaçırılır.

İki yönlü iletişim için SignalR kullanın.

## Kendi behavior'ınız

`IStreamBehavior<TQuery, T>` bütün akışı görür ve aynı `AddBehavior` ile eklenir. [İngilizce sayfada](../guide/streams.md) kayıt sayan bir örnek var.

Sonraki: [çok projeli çözümler](moduller.md)
