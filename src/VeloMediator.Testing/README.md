# VeloMediator.Testing

Test helpers for [VeloMediator](https://www.nuget.org/packages/VeloMediator), a source-generated mediator for .NET.

```shell
dotnet add package VeloMediator.Testing
```

```csharp
// A class that sends messages, with answers that you choose
var mediator = new FakeMediator();
mediator.Setup((GetOrder query) => new Order(query.Id, "keyboard"));
await new OrdersController(mediator).Get(7);
mediator.ShouldHaveSent<GetOrder>(q => q.Id == 7);

// The real pipeline, with a recorder
services.AddMediator(m => m.AddModule<OrdersModule>());
services.RecordMessages();
await provider.SendInScope(new PlaceOrder("keyboard"));
provider.GetRequiredService<MessageRecorder>().ShouldHavePublished<OrderPlaced>();
```

It works with every test framework, and with `WebApplicationFactory`.

[Guide to testing](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/testing.md)

[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Repository](https://github.com/sameturesin/VeloMediator) ·
[Changelog](https://github.com/sameturesin/VeloMediator/blob/main/CHANGELOG.md)

Apache-2.0
