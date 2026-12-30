# Test

```shell
dotnet add package VeloMediator.Testing --prerelease
```

## Tek başına handler veya behavior

Düz sınıflardır, `new` ile oluşturulur. Behavior'da pipeline'ın geri kalanı yerine `From` kullanılır:

```csharp
var next = RequestPipeline<PlaceOrder, int>.From((request, ct) => ValueTask.FromResult(42));
var response = await new ValidationBehavior<PlaceOrder, int>().Handle(new PlaceOrder(""), next, ct);
```

`NotificationPipeline` ve `StreamPipeline` tiplerinde de aynı metot vardır.

## Mesaj gönderen sınıf

`FakeMediator` hazırladığınız yanıtı döner ve aldığı mesajları hatırlar:

```csharp
var mediator = new FakeMediator();
mediator.Setup((GetOrder query) => new Order(query.Id, "klavye"));

await new OrdersController(mediator).Get(7);

mediator.ShouldHaveSent<GetOrder>(q => q.Id == 7);
mediator.ShouldNotHavePublished<OrderPlaced>();
```

Yanıtı hazırlanmamış istek, açıklamalı bir hata verir. Yalnız `Unit` için hazırlık gerekmez. Kolay oluşturulabiliyorsa gerçek handler'ı yeğleyin; her şeyi hazır yanıtla dolu test az şey kanıtlar.

## Gerçek pipeline içinde handler

Gerçek kaydı kullanın, yalnız dış bağımlılıkları değiştirin:

```csharp
var services = new ServiceCollection();
services.AddSingleton<IMailer, FakeMailer>();
services.AddMediator(m => m.AddModule<OrdersModule>().AddBehavior(typeof(ValidationBehavior<,>)));
services.RecordMessages(); // AddMediator'dan sonra
await using var provider = services.BuildServiceProvider(validateScopes: true);

await provider.SendInScope(new PlaceOrder("klavye"), ct);

provider.GetRequiredService<MessageRecorder>().ShouldHavePublished<OrderPlaced>();
```

Handler'lar gerektiğinde oluşturulur; test etmediğiniz handler'ların bağımlılıklarını kaydetmeniz gerekmez. Aynı yardımcılar `WebApplicationFactory` nesnesinin `Services` özelliğinde de çalışır.

## Outbox

EF Core ile worker'ı beklemeyin. Mesajları test istediği anda teslim ettirin (`VeloMediator.EntityFrameworkCore`, 1.0.0-preview.4 ve sonrası):

```csharp
await provider.SendInScope(new PlaceOrder("klavye"), ct);
await provider.DeliverOutboxAsync(cancellationToken: ct);          // handler'ların sakladıkları da dahil

await provider.DeliverOutboxAsync(until: DateTimeOffset.UtcNow.AddDays(2), ct); // yarının hatırlatması, bugün
```

`until` verildiğinde, handler'ın o çağrı sırasında ileri tarihe koyduğu mesaj sıradaki çağrıyı bekler. Handler'ın istisnası teste `AggregateException` olarak gelir. Bunun için `o.RunWorker = false` yapın; aynı anda çalışan worker mesajların bir kısmını alır ve hatalarını yalnız loglar. Gerçek SQL Server veya PostgreSQL kullanın, örneğin Testcontainers ile.

Aynı süreçteki sağlayıcılar birbirini etkilemez, testler paralel koşabilir.

Sonraki: [performans](performans.md)
