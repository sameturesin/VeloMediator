# Getting started

You need .NET 10 or later.

```shell
dotnet new web -n Shop && cd Shop
dotnet add package VeloMediator --prerelease
```

Replace `Program.cs`:

```csharp
using VeloMediator;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddMediator(m => m.AddModule<ShopModule>());

var app = builder.Build();
app.MapPost("/orders", (PlaceOrder command, ISender sender, CancellationToken ct) => sender.Send(command, ct));
app.MapGet("/orders/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetOrder(id), ct));
app.Run();

// One module for each project that has handlers. The generator writes the other half.
[MediatorModule]
public sealed partial class ShopModule;

public sealed record PlaceOrder(string Product) : ICommand<int>;

internal sealed class PlaceOrderHandler(OrderStore store) : IRequestHandler<PlaceOrder, int>
{
    public ValueTask<int> Handle(PlaceOrder request, CancellationToken cancellationToken) => new(store.Add(request.Product));
}

public sealed record GetOrder(int Id) : IQuery<string?>;

internal sealed class GetOrderHandler(OrderStore store) : IRequestHandler<GetOrder, string?>
{
    public ValueTask<string?> Handle(GetOrder request, CancellationToken cancellationToken) => new(store.Find(request.Id));
}

public sealed class OrderStore
{
    private readonly List<string> _orders = [];

    public int Add(string product)
    {
        _orders.Add(product);
        return _orders.Count;
    }

    public string? Find(int id) => id > 0 && id <= _orders.Count ? _orders[id - 1] : null;
}
```

Run it with `dotnet run --urls http://localhost:5000` and try:

```shell
curl -X POST localhost:5000/orders -H "Content-Type: application/json" -d '{"product":"keyboard"}'   # 1
curl localhost:5000/orders/1                                                                          # keyboard
```

Now delete `GetOrderHandler` and build again. The build fails with `VMED001: No handler for 'GetOrder'`, not the first user.

## Less typing

```shell
dotnet new install VeloMediator.Templates@1.0.0-preview.2
dotnet new velo-query -n GetOrder --response "string?"
```

The other templates are `velo-module`, `velo-command` and `velo-notification`.

Next: [messages, handlers and lifetimes](messages.md)
