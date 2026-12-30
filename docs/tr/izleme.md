# İz, ölçüm ve mesaj haritası

## İz ve ölçüm

Yerleşiktir. OpenTelemetry'ye adı söylemek yeter:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource("VeloMediator"))
    .WithMetrics(m => m.AddMeter("VeloMediator"));
```

| Activity | Ne kadar sürer |
|---|---|
| `Send PlaceOrder` | çağrıdan yanıta kadar |
| `Stream ExportOrders` | ilk kayıttan okuma bitene kadar; okuyanın işi de dahildir |
| `Publish OrderPlaced` | `Publish` dönene kadar |
| `Handle OrderPlaced` | arka plandaki her handler, yayımlayanın izi içinde |
| `Deliver OrderConfirmed` | bir [outbox](efcore.md) mesajının her handler'ı ve transaction'ı, komutun izi içinde |

`velomediator.message.duration` histogramı aynı süreyi saniye olarak ölçer. Etiketler: mesajın tip adı, türü, istisna varsa onun tipi (`error.type`) ve başarısız sonucun türü (`velomediator.failure.kind`, örneğin `validation` veya `not_found`; 1.0.0-preview.4 ve sonrası).

- Dinleyen yoksa hiçbir nesne oluşturulmaz, bellek ayrılmaz.
- **Mesajın içeriği ve istisnanın metni hiçbir zaman yazılmaz.** İkisinde de kişisel veri olabilir.
- Çağıranın iptali hata sayılmaz.
- Başarısız sonuç, sonuç tipiniz `IHasFailure` uyguluyorsa görülür. Yalnız türü yazılır. `unexpected` ve `unavailable` izi hatalı işaretler; `validation` gibi diğerleri işaretlemez, çünkü bozulan bir şey yoktur.

[Outbox](efcore.md#izleme) worker'ı da teslim edemediklerini bildirir.

## Mesaj haritası

Hangi mesajı kim işliyor, hangi behavior'lar çalışıyor, sonra ne oluyor? Derleme yazsın:

```xml
<!-- Bütün projeler katılsın diye Directory.Build.props içinde -->
<PropertyGroup>
  <VeloMediatorMessageMap>true</VeloMediatorMessageMap>
</PropertyGroup>
```

`AddMediator` çağıran her projede `message-map.md` ve `message-map.json` oluşur ([örnek](../../samples/ModularSample/App/message-map.md)). Bunları depoya ekleyin; pull request, mesaj akışının nasıl değiştiğini de göstersin. `VeloMediatorMessageMapFolder` ile başka klasör seçilir.

"Publishes" sütunu handler'ın içindeki `Publish` çağrılarından gelir; handler'ın kullandığı sınıflara bakılmaz.

## Mesajdan handler'a

Mesajı `partial` yazarsanız editördeki açıklamasında handler'ına bağlantı görünür:

```csharp
public sealed partial record PlaceOrder(string Product) : ICommand<int>;
```

Sonraki: [test](test.md)
