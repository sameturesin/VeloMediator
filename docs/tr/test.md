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

Aynı süreçteki sağlayıcılar birbirini etkilemez, testler paralel koşabilir.

Sonraki: [performans](performans.md)
