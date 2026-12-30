# Mesajlar, handler'lar ve ömürleri

| Mesaj | Handler | Çağrı |
|---|---|---|
| `ICommand<TResponse>`: bir şeyi değiştirir | `IRequestHandler<TRequest, TResponse>`, tam bir tane | `sender.Send(...)` |
| `IQuery<TResponse>`: yalnız okur | aynı | `sender.Send(...)` |
| `IRequest<TResponse>`: ikisi de değil; ikisinin temeli | aynı | `sender.Send(...)` |
| `IStreamQuery<T>`: kayıtları tek tek döner | `IStreamQueryHandler<TQuery, T>`, tam bir tane | `sender.Stream(...)` |
| `INotification`: bir şey oldu | `INotificationHandler<TNotification>`, istenen sayıda | `publisher.Publish(...)` |

Mesajlar class, record veya struct olabilir. Handler'lar `internal` olabilir. Yalnız kendi projesinin gönderdiği mesajlar da `internal` olabilir.

Sonucu olmayan istek `Unit` döner:

```csharp
public sealed record CancelOrder(int Id) : ICommand<Unit>;
```

## Kendi mesaj arayüzünüz

Projelerin çoğu hep kendi sonuç tipini döner. Bunu bir kez yazın:

```csharp
public interface ICommand : ICommand<Result>;
public interface IQueryOf<T> : IQuery<Result<T>>;
```

Generator kalıtımı izler; `record CancelOrder(int Id) : ICommand` için yazılan handler bulunur.

## Birçok tip için tek handler

Her entity için aynı iş yapılıyorsa tek sınıf yeter (1.0.0-preview.4 ve sonrası):

```csharp
public sealed record EntityCreated<T>(T Entity) : INotification;

internal sealed class WriteHistory<T>(ShopDb db) : INotificationHandler<EntityCreated<T>> where T : IEntity { /* ... */ }

public sealed record GetById<T>(int Id) : IQuery<Result<T>>;

internal sealed class GetByIdHandler<T>(ShopDb db) : IRequestHandler<GetById<T>, Result<T>> where T : class, IEntity { /* ... */ }
```

Generator, handler'ı **kısıtı karşılayan ve handler'ın projesinden görülebilen her tip için** kaydeder: soyut ve generic olmayan sınıflar ve struct'lar. Çalışırken hiçbir şey aranmaz, bu yüzden native AOT ile de çalışır. Bunun için handler'ın, mesajda geçen tek bir tip parametresi ve size ait bir tiple kısıtı olmalıdır.

- **Kuralın istisnası:** `GetById<Order>` için kendiniz bir handler yazarsanız o istekte generic olanın yerine geçer. Bildirim ise ikisine de ulaşır.
- **Yalnız başka bir projenin bildiği tipler**, birden çok tip parametreli veya kısıtsız handler'lar: modül bunları adıyla belirtir.

  ```csharp
  [MediatorModule, ModuleHandler(typeof(WriteHistory<Invoice>))]
  public sealed partial class BillingModule;
  ```

- Hiçbir tipe uymayan handler bildirilir ([VMED005](../diagnostics/VMED005.md), [VMED037](../diagnostics/VMED037.md)). Kimsenin işlemediği generic bir isteğin `Send` çağrısı da bildirilir ([VMED001](../diagnostics/VMED001.md)). Bir entity'nin oluşturduğu ve hiçbir handler'ı kayıtlı olmayan bildirim ise **bildirilmez**.
- Saklanan mesajın her tip için bir adı olmalıdır, bu yüzden `IOutboxMessage` kendisi generic olamaz. Bir sınıf türetin: `[MessageName("orders.order-created.v1")] public sealed record OrderCreated(...) : ...`.
- Log gibi *her* mesajın çevresindeki iş için [behavior](behaviorlar.md) kullanın.

## En küçük arayüzü alın

`ISender` gönderir, `IPublisher` yayımlar, `IMediator` ikisini de yapar. Yalnız `ISender` alan sınıf yanlışlıkla bildirim yayımlayamaz.

## Tipi çalışırken belli olan mesaj

```csharp
object? response = await sender.Send((object)message, cancellationToken);
await publisher.Publish((object)notification, cancellationToken);
```

## Ömürler

| Parça | Varsayılan | Nasıl değişir |
|---|---|---|
| Handler | Scoped | Sınıfın üstünde `[HandlerLifetime(Lifetime.Singleton)]` |
| Behavior | Transient | `AddBehavior` metodunun ikinci parametresi |
| `ISender`, `IPublisher`, `IMediator` | Transient | Değişmez; durumu olmayan küçük bir nesnedir |

Scoped olduğu için handler `DbContext` alabilir. Web isteğinde scope zaten vardır. Zamanlayıcıda veya konsol uygulamasında siz açarsınız:

```csharp
await using var scope = provider.CreateAsyncScope();
await scope.ServiceProvider.GetRequiredService<ISender>().Send(new CloseDay(), cancellationToken);
```

Unutursanız `Send` hata verir ve nedenini söyler. Scoped servisi asla kök sağlayıcıdan almaz.

Handler'ın bağımlılıkları, o handler'a mesaj geldiğinde oluşturulur. Bir constructor hata verirse yalnız o mesaj etkilenir; sonraki çağrıda yeniden denenir.

## İptal

`CancellationToken` değerini her çağrıda iletin. Unutulanı [VMED017](../diagnostics/VMED017.md) gösterir, otomatik düzeltme ekler.

Sonraki: [behavior'lar ve başarısız yanıtlar](behaviorlar.md)
