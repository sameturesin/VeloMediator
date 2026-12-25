using CoreSample;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator;

var services = new ServiceCollection();
services.AddScoped<OrderStore>();
services.AddMediator(m =>
{
    m.AddModule<OrdersModule>();
    m.AddBehavior(typeof(LoggingBehavior<,>));      // every request
    m.AddBehavior(typeof(ConfirmationBehavior<,>)); // commands only: see its constraint
});

await using var provider = services.BuildServiceProvider(validateScopes: true);
await using var scope = provider.CreateAsyncScope();
var sender = scope.ServiceProvider.GetRequiredService<ISender>();

var id = await sender.Send(new PlaceOrder("keyboard"));
var order = await sender.Send(new GetOrder(id));
Console.WriteLine($"Order {order?.Id}: {order?.Product}");
Console.WriteLine($"Orders: {await sender.Send((object)new CountOrders())}");
return order is { Id: 1, Product: "keyboard" } ? 0 : 1;
