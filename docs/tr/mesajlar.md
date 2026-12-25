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
