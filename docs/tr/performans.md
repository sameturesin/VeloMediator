# Performans

Hiçbir şey yapmanız gerekmez. Varsayılanlar, scoped servis kullanan bir uygulama için hızlı olanlardır. Veritabanına giden bir istek zaten mediator'dan binlerce kat uzun sürer. Diğer kütüphanelerle karşılaştırma [ölçümlerde](../benchmarks/preview-2.md) (İngilizce).

Hiç I/O yapmadan milyonlarca kez çalışan bir yolunuz varsa üç ayar var.

## 1. Scoped bir şey yoksa singleton

```csharp
[HandlerLifetime(Lifetime.Singleton)]
internal sealed class ConvertUnitsHandler : IRequestHandler<ConvertUnits, double> { ... }

m.AddBehavior(typeof(MetricsBehavior<,>), ServiceLifetime.Singleton);
```

Bir mesajın handler'ı ve bütün behavior'ları singleton ise senkron `Send` hiç bellek ayırmaz. Kapsayıcıya sorulmaz, mesaj scope olmadan da gönderilebilir. `DbContext` alan singleton derleme hatasıdır ([VMED014](../diagnostics/VMED014.md)).

## 2. Gereksiz scoped behavior kullanmayın

Transient behavior, scoped olandan ucuzdur; kapsayıcı onu hatırlamak zorunda kalmaz. Varsayılan bu yüzden transient. Scoped yalnız aynı scope'taki iki `Send` arasında durum tutan behavior için gerekir.

## 3. Interceptor

```xml
<PropertyGroup>
  <VeloMediatorInterceptors>true</VeloMediatorInterceptors>
</PropertyGroup>
```

Derleyici bu projedeki `Send` ve `Publish` çağrılarını daha kısa bir yolla değiştirir. Kodunuz değişmez. Mesajın tam tipi derlemede belliyse çalışır: sealed class, sealed record veya struct. Diğer çağrılar eskisi gibi kalır.

Varsayılan olarak kapalıdır: yalnız nanosaniye kazandırır ve "Step into" ile bir üretilmiş metot daha görünür. Testlerdeki sahte mediator bütün çağrıları almaya devam eder.

## Kendi durumunuzu ölçün

İçi yavaş olan handler burada hızlanmaz. Önce [izlere](izleme.md) bakın; her mesajın gerçekte ne kadar sürdüğünü gösterirler.
