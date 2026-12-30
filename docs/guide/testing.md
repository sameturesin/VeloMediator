# Testing

```shell
dotnet add package VeloMediator.Testing --prerelease
```

## A handler or a behavior alone

They are plain classes. For a behavior, `From` stands in for the rest of the pipeline:

```csharp
var next = RequestPipeline<PlaceOrder, int>.From((request, ct) => ValueTask.FromResult(42));
var response = await new ValidationBehavior<PlaceOrder, int>().Handle(new PlaceOrder(""), next, ct);
```

`NotificationPipeline` and `StreamPipeline` have the same method.

## A class that sends messages

`FakeMediator` answers with what you prepare and remembers what it received:

```csharp
var mediator = new FakeMediator();
mediator.Setup((GetOrder query) => new Order(query.Id, "keyboard"));

await new OrdersController(mediator).Get(7);

mediator.ShouldHaveSent<GetOrder>(q => q.Id == 7);
mediator.ShouldNotHavePublished<OrderPlaced>();
```

A request without a prepared response fails with an explanation. Only `Unit` needs no preparation. Prefer a real handler where it is easy to create; a test full of prepared answers proves little.

## A handler in its real pipeline

Use the real registration and replace only what is outside:

```csharp
var services = new ServiceCollection();
services.AddSingleton<IMailer, FakeMailer>();
services.AddMediator(m => m.AddModule<OrdersModule>().AddBehavior(typeof(ValidationBehavior<,>)));
services.RecordMessages(); // after AddMediator
await using var provider = services.BuildServiceProvider(validateScopes: true);

await provider.SendInScope(new PlaceOrder("keyboard"), ct);

provider.GetRequiredService<MessageRecorder>().ShouldHavePublished<OrderPlaced>();
```

Handlers are created on demand, so the dependencies of other handlers do not have to be registered. The same helpers work on the `Services` of a `WebApplicationFactory`.

## The outbox

With EF Core, do not wait for the worker. Deliver the messages when the test wants it (`VeloMediator.EntityFrameworkCore`, since 1.0.0-preview.4):

```csharp
await provider.SendInScope(new PlaceOrder("keyboard"), ct);
await provider.DeliverOutboxAsync(cancellationToken: ct);          // also what the handlers store

await provider.DeliverOutboxAsync(until: DateTimeOffset.UtcNow.AddDays(2), ct); // the reminder of tomorrow, today
```

With `until`, messages that a handler schedules during the call wait for the next call. An exception of a handler arrives in the test as an `AggregateException`. For that, set `o.RunWorker = false`; a worker that runs at the same time takes some of the messages and only logs their errors. Use a real SQL Server or PostgreSQL, for example with Testcontainers.

Several providers in one process do not influence each other, so tests can run in parallel.

Next: [performance and interceptors](performance.md)
