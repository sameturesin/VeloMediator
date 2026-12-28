# Başlangıç

.NET 10 veya üstü gerekir.

```shell
dotnet new web -n Shop && cd Shop
dotnet add package VeloMediator --prerelease
```

`Program.cs` dosyasını şununla değiştirin:

```csharp
using VeloMediator;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddMediator(m => m.AddModule<ShopModule>());

var app = builder.Build();
app.MapPost("/orders", (PlaceOrder command, ISender sender, CancellationToken ct) => sender.Send(command, ct));
app.MapGet("/orders/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetOrder(id), ct));
app.Run();

// Handler içeren her projede bir modül olur. Diğer yarısını generator yazar.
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

`dotnet run --urls http://localhost:5000` ile çalıştırıp deneyin:

```shell
curl -X POST localhost:5000/orders -H "Content-Type: application/json" -d '{"product":"klavye"}'   # 1
curl localhost:5000/orders/1                                                                        # klavye
```

Şimdi `GetOrderHandler` sınıfını silip yeniden derleyin. Hatayı ilk kullanıcı değil, derleme görür: `VMED001`.

## Daha az yazmak için

```shell
dotnet new install VeloMediator.Templates@1.0.0-preview.1
dotnet new velo-query -n GetOrder --response "string?"
```

Diğer şablonlar: `velo-module`, `velo-command`, `velo-notification`.

Sonraki: [mesajlar, handler'lar ve ömürleri](mesajlar.md)
