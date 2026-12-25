# Bildirimler

Bildirim, bir şeyin olduğunu söyler. Yayımlayan, kimin dinlediğini bilmez.

```csharp
public sealed record OrderPlaced(int OrderId) : INotification;

internal sealed class SendReceipt(IMailer mailer) : INotificationHandler<OrderPlaced>
{
    public async ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) =>
        await mailer.SendReceipt(notification.OrderId, cancellationToken);
}

await publisher.Publish(new OrderPlaced(order.Id), cancellationToken);
```

## Dört strateji

Handler'ların nasıl çalışacağını bildirimin kendisi seçer. Karar her çağrıda değil, tek yerdedir:

```csharp
[NotificationStrategy(PublishStrategy.Parallel)]
public sealed record PricesChanged : INotification;
```

| Strateji | Handler'lar | Scope | Biri hata verirse |
|---|---|---|---|
| `Sequential` (varsayılan) | sırayla | yayımlayanın scope'u | kalanlar çalışmaz, `Publish` hata verir |
| `SequentialContinueOnError` | sırayla | yayımlayanın scope'u | kalanlar çalışır, `Publish` sonda `AggregateException` verir |
| `Parallel` | aynı anda | her handler için ayrı | kalanlar çalışır, `Publish` sonda `AggregateException` verir |
| `Background` | `Publish` döndükten sonra | her handler için ayrı | loglanır |

**Hangisi?** Handler'lar aynı transaction'a aitse `Sequential` kalsın: yayımlayanın `DbContext` nesnesini paylaşırlar. `Parallel` seçilirse her handler kendi `DbContext` nesnesini alır, çünkü bir `DbContext` iki iş parçacığında kullanılamaz. Bu yüzden henüz kaydedilmemiş değişiklikleri görmez.

## Arka plan "kaybolabilir" demektir

`Background`, bekleyen bildirimleri bellekte tutar. **Süreç çökerse kaybolurlar.** Arada bir eksik kalması sorun olmayan işlerde kullanın, örneğin önbellek ısıtma. Sipariş onayı böyle bir iş değildir; onun için [outbox](efcore.md#outbox) kullanın.

- Kuyruk 1000 bildirim alır. Doluysa `Publish` bekler. Arka plandan yayımlayan handler kendini beklemez; işi doğrudan yapar.
- Bildirimler tek tek işlenir.
- Uygulama kapanırken kuyruk en çok 30 saniye boşaltılır. Kalanların sayısı uyarı olarak loglanır.
- Yayımlayanın `CancellationToken` değeri iletilmez; yoksa biten web isteği işi iptal ederdi.
- Host kullanmıyorsanız sağlayıcıyı kapatmadan önce kuyruğu siz durdurun: `foreach (var s in provider.GetServices<IHostedService>()) await s.StopAsync(ct);`

```csharp
m.ConfigureBackground(o =>
{
    o.Capacity = 5000;
    o.ShutdownTimeout = TimeSpan.FromSeconds(10); // HostOptions.ShutdownTimeout da sınırlar
});
```

## Bilmekte fayda var

- Farklı projelerdeki handler'ların hepsi çalışır: önce `AddModule` sırası, modül içinde ada göre. Handler'lar arasındaki sıraya güvenmeyin; sıra önemliyse tek handler yazın.
- Yalnız **tam tipin** handler'ları çalışır. Üst tipi veya arayüzü dinleyen handler uyarı verir ([VMED023](../diagnostics/VMED023.md)).
- Bütün bildirimleri ilgilendiren iş için behavior yazın. Her handler'ın çevresinde, o handler'ın scope'unda çalışır:

```csharp
public sealed class LogNotification<TNotification>(ILogger<TNotification> logger) : INotificationBehavior<TNotification>
    where TNotification : INotification
{
    public ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        logger.LogInformation("{Notification} is handled", typeof(TNotification).Name);
        return next.Invoke(notification, cancellationToken);
    }
}
```

Sonraki: [stream](stream.md)
