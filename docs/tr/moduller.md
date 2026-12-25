# Çok projeli çözümler

Handler içeren her projede bir modül olur. Handler'lar `internal` kalır, mesajlar da kalabilir.

```csharp
// Orders projesi
[MediatorModule]
public sealed partial class OrdersModule;
```

Uygulama modülleri ve behavior'ları seçer:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddModule<BillingModule>()
    .AddBehavior(typeof(LoggingBehavior<,>)));
```

Başka bir uygulama, örneğin bir worker, aynı modülleri başka behavior'larla kullanabilir.

## Derleme neyi denetler

- Referans verilen ama eklenmeyen modül uyarıdır ([VMED011](../diagnostics/VMED011.md)). Otomatik düzeltme ekler.
- Hiçbir projede handler'ı olmayan public mesaj, uygulamada hatadır ([VMED001](../diagnostics/VMED001.md)).
- Aynı isteği işleyen iki modül hatadır ([VMED002](../diagnostics/VMED002.md)).

## Kendi kısıtı olan behavior ve internal mesaj

Yukarıdaki `LoggingBehavior`, `internal` olanlar dahil bütün mesajlarda çalışır. Şöyle bir behavior ise farklıdır:

```csharp
public sealed class AuditBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IAuditable
```

Generator burada her mesajın adını yazmak zorundadır, uygulama ise `internal` mesajın adını yazamaz. Bunu modül yapar:

```csharp
[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
public sealed partial class OrdersModule;
```

Bu satır yalnız hazırlık yapar. Behavior'ın çalışıp çalışmayacağına ve sırasına yine uygulamadaki `AddBehavior` karar verir. Satır unutulursa derleme durur ([VMED020](../diagnostics/VMED020.md)); behavior sessizce atlanmaz.

## Modüller nasıl konuşur

- **Sormak:** diğer modüldeki public bir sorgu veya arayüz.
- **Haber vermek:** bildirim yayımlamak. Diğer modül dinler; iki taraf birbirinin handler'larını bilmez.

[samples/ModularSample](../../samples/ModularSample) ikisini de gösterir. [samples/CleanArchitecture](../../samples/CleanArchitecture) aynısını bir web API'de yapar.

Sonraki: [iz, ölçüm ve mesaj haritası](izleme.md)
