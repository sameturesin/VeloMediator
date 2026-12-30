# Performans

Hiçbir şey yapmanız gerekmez. Varsayılanlar, scoped servis kullanan bir uygulama için hızlı olanlardır. Veritabanına giden bir istek zaten mediator'dan binlerce kat uzun sürer. Diğer kütüphanelerle karşılaştırma [ölçümlerde](../benchmarks/preview-2.md), güncel kodun önceki sürümle karşılaştırması [yeni ölçümlerde](../benchmarks/preview-4.md), yeni özelliklerin maliyeti [ayrı bir sayfada](../benchmarks/features.md) (İngilizce).

Hiç I/O yapmadan milyonlarca kez çalışan bir yolunuz varsa yapabileceğiniz iki şey, kendiliğinden olan bir şey var.

## 1. Scoped bir şey yoksa singleton

```csharp
[HandlerLifetime(Lifetime.Singleton)]
internal sealed class ConvertUnitsHandler : IRequestHandler<ConvertUnits, double> { ... }

m.AddBehavior(typeof(MetricsBehavior<,>), ServiceLifetime.Singleton);
```

Bir mesajın handler'ı ve bütün behavior'ları singleton ise senkron `Send` hiç bellek ayırmaz. Kapsayıcıya sorulmaz, mesaj scope olmadan da gönderilebilir. `DbContext` alan singleton derleme hatasıdır ([VMED014](../diagnostics/VMED014.md)).

## 2. Gereksiz scoped behavior kullanmayın

Transient behavior, scoped olandan ucuzdur; kapsayıcı onu hatırlamak zorunda kalmaz. Varsayılan bu yüzden transient. Scoped yalnız aynı scope'taki iki `Send` arasında durum tutan behavior için gerekir.

## 3. Interceptor: Release derlemesinde kendiliğinden açık

Optimize edilmiş derlemelerde derleyici `Send` ve `Publish` çağrılarını daha kısa bir yolla değiştirir. Sizin bir şey yapmanız gerekmez, kodunuz da değişmez. `sender.Send(new PlaceOrder("keyboard"))` gibi mesajın tipi derlemede belliyse yol en kısadır. Tipi `IRequest<T>` olan bir değişkenle veya kendi generic metodunuzun içinden yapılan çağrı da neredeyse aynı kazancı sağlar. Yalnız `object` ile yapılan çağrı olduğu gibi kalır. Testlerdeki sahte mediator bütün çağrıları almaya devam eder.

Debug derlemesinde kapalıdır; böylece "Step into" her adımı gösterir. Bir projenin bütün derlemeleri için siz karar vermek isterseniz:

```xml
<PropertyGroup>
  <VeloMediatorInterceptors>false</VeloMediatorInterceptors>
</PropertyGroup>
```

## Kendi durumunuzu ölçün

İçi yavaş olan handler burada hızlanmaz. Önce [izlere](izleme.md) bakın; her mesajın gerçekte ne kadar sürdüğünü gösterirler.
