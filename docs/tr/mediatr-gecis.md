# MediatR'dan geçiş

Bu kılavuz MediatR 12 içindir. Herkese açık belgelere ve 12.5.0 sürümünün davranışına dayanır. VeloMediator'ın MediatR veya Lucky Penny Software ile bağı yoktur.

İşin çoğu mekaniktir; gözden kaçanı derleyici bulur. Elle geçerken proje proje ilerleyebilirsiniz. Geçiş sırasında iki kütüphane aynı uygulamada kayıtlı olabilir. Arayüz adları aynı olduğu için bir dosyada yalnız birinin namespace'ini kullanın.

## İşin çoğunu araç yapar

```bash
dotnet tool install --global VeloMediator.Migration --prerelease
cd Cozumum
velomediator-migrate            # neyin değişeceğini gösterir, hiçbir şey yazmaz
velomediator-migrate --write    # dosyaları değiştirir
```

Araç klasördeki bütün C# projelerinde mesajları, handler'ları, behavior'ları, `AddMediatR` çağrısını, paket başvurularını ve global using satırlarını çevirir. Ön ve son işleyiciler (pre/post-processor) behavior olur. Biçimlendirmeniz ve yorumlarınız korunur.

`--write`, commit edilmemiş değişikliği olmayan bir Git deposu ister. Sonra `git diff` ile bakın. Geri almak için `git restore .` yazın ve eklenen modül dosyalarını `git clean` ile silin.

Razor dosyalarında yalnız `@using` ve `@inject` satırlarını değiştirir. Karar veremediği yerleri dosya ve satır numarasıyla listeler; kayıt kodunda `TODO VeloMediator` yorumu bırakır. Kodu derlemeden, metin olarak okur. Bu yüzden ardından çözümü derleyin ve testlerinizi çalıştırın. [Davranış farklarını](#davranış-farkları) her durumda okuyun.

`--commands-and-queries` seçeneği, adı `Command` veya `Query` ile biten mesajlarda `IRequest` yerine `ICommand` veya `IQuery` yazar.

Aşağıdaki adımlar aracın yaptıklarıdır. Aracın değişikliklerini okurken veya elle geçerken kullanın.

## 1. Paketi değiştirin

```diff
- <PackageReference Include="MediatR" Version="12.5.0" />
+ <PackageReference Include="VeloMediator" Version="..." />
```

`using MediatR;` satırı `using VeloMediator;` olur.

## 2. Modül ekleyin, kaydı değiştirin

```diff
- services.AddMediatR(c => c.RegisterServicesFromAssembly(typeof(PlaceOrder).Assembly));
+ services.AddMediator(m => m.AddModule<OrdersModule>());
```

```csharp
[MediatorModule]
public sealed partial class OrdersModule; // handler içeren her projede
```

## 3. Handler `ValueTask` döner

```diff
-     public async Task<Order?> Handle(GetOrder request, CancellationToken cancellationToken)
+     public async ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken)
```

`async` kullanmayan handler'larda `Task.FromResult(x)` yerine `ValueTask.FromResult(x)` yazılır.

`Send` sonucunu saklayıp iki kez bekleyen veya `Task.WhenAll` metoduna veren kod `.AsTask()` ister.

## 4. Yanıtı olmayan istekler

```diff
- public sealed record CancelOrder(int Id) : IRequest;
- internal sealed class CancelOrderHandler : IRequestHandler<CancelOrder>
+ public sealed record CancelOrder(int Id) : ICommand<Unit>;
+ internal sealed class CancelOrderHandler : IRequestHandler<CancelOrder, Unit>
```

Handler `ValueTask<Unit>` döner, son satırı `return Unit.Value;` olur.

## 5. Komut mu, sorgu mu?

`IRequest<T>` çalışmaya devam eder, bu adım bekleyebilir. Yalnız komutlarda çalışacak bir behavior yazdığınızda işe yarar:

```diff
- public sealed record PlaceOrder(string Product) : IRequest<int>;
+ public sealed record PlaceOrder(string Product) : ICommand<int>;
```

## 6. Behavior'lar

```diff
-     where TRequest : notnull
+     where TRequest : IRequest<TResponse>
...
-     public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
+     public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
...
-         return await next();
+         return await next.Invoke(request, cancellationToken);
```

```diff
- c.AddOpenBehavior(typeof(LoggingBehavior<,>));
+ m.AddBehavior(typeof(LoggingBehavior<,>));
```

Behavior doğrudan `services.AddTransient(typeof(IPipelineBehavior<,>), ...)` ile kaydedildiyse `AddMediator` içine taşıyın. VeloMediator behavior'ları kapsayıcıda aramaz.

## 7. Bildirimler

Handler `Task` yerine `ValueTask` döner. Bütün uygulama için tek bir yayımlayıcı seçmek yerine, her bildirim [stratejisini](bildirimler.md#dört-strateji) kendi belirler. Oradaki varsayılan `ForeachAwaitPublisher`, `Sequential` stratejisine denktir. `TaskWhenAllPublisher` ise `Parallel` stratejisine denktir; farkı, burada her handler'ın kendi scope'unu almasıdır.

## 8. Stream

| MediatR | VeloMediator |
|---|---|
| `IStreamRequest<T>` | `IStreamQuery<T>` |
| `IStreamRequestHandler<TRequest, T>` | `IStreamQueryHandler<TQuery, T>` |
| `sender.CreateStream(request, ct)` | `sender.Stream(query, ct)` |
| `IStreamPipelineBehavior<TRequest, T>` | `IStreamBehavior<TQuery, T>` |

## Karşılığı olmayanlar

| MediatR | Yerine |
|---|---|
| `IRequestPreProcessor`, `IRequestPostProcessor` | `next.Invoke` öncesinde veya sonrasında kod çalıştıran behavior. Araç bunu yazar |
| `IRequestExceptionHandler`, `IRequestExceptionAction` | `try` ve `catch` içeren behavior |
| Bildirimin üst tipi için handler | [Bildirim behavior'ı](bildirimler.md#bilmekte-fayda-var) veya her tip için ayrı handler arayüzü |
| Generic handler, `class H<T> : IRequestHandler<Get<T>, T>` | Aynı sınıf, `where T : IEntity` gibi size ait bir kısıtla (1.0.0-preview.4 ve sonrası). Bkz. [birçok tip için tek handler](mesajlar.md#birçok-tip-için-tek-handler) |

## Davranış farkları

- **Handler'lar transient değil, scoped.** Aynı scope'taki iki `Send` aynı handler nesnesini kullanır. Kendi alanı olmayan handler bunu fark etmez.
- **Scope şarttır.** Handler ve bütün behavior'ları singleton değilse kök sağlayıcıdan `Send` hata verir.
- **Denetim derlemededir.** Eskiden ilk istekte görünen hatalar artık derlemeyi durdurur. İlk derlemede birkaç tane bekleyin.

## Kontrol listesi

- [ ] Derlemede `VMED` hatası veya uyarısı yok
- [ ] Her behavior eskiden çalıştığı yerde çalışıyor; [mesaj haritası](izleme.md#mesaj-haritası) bunu bütün uygulama için gösterir
- [ ] Entegrasyon testleri geçiyor
- [ ] `MediatR` proje dosyalarından ve dolaylı bağımlılıklardan çıktı: `dotnet list package --include-transitive`
