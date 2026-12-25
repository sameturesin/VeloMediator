using Microsoft.Extensions.DependencyInjection;
using ModularSample.Billing;
using ModularSample.Catalog;
using ModularSample.Orders;
using ModularSample.Kernel;
using VeloMediator;

var services = new ServiceCollection().AddScoped<ActivityLog>().AddSingleton<PriceList>().AddOrders();
services.AddMediator(m => m
    .AddModule<CatalogModule>()
    .AddModule<OrdersModule>()
    .AddModule<BillingModule>()
    .AddBehavior(typeof(LogBehavior<,>))
    .AddBehavior(typeof(AuditBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(LogNotificationBehavior<>))
    .AddBehavior(typeof(CountItemsBehavior<,>)));

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
await using var scope = provider.CreateAsyncScope();
var sender = scope.ServiceProvider.GetRequiredService<ISender>();

Console.WriteLine(await sender.Send(new GetPrice("keyboard")));
Console.WriteLine(await sender.Send(new PlaceOrder("keyboard", 2)));
Console.WriteLine(await sender.Send(new PlaceOrder("keyboard", 0)));
Console.WriteLine(await sender.Send(new SendInvoice(1)));
Console.WriteLine($"Total of the day: {await scope.ServiceProvider.GetRequiredService<OrderJobs>().CloseDay(CancellationToken.None)}");

await foreach (var item in sender.Stream(new ListPrices()))
{
    Console.WriteLine(item);
}

var log = string.Join('\n', scope.ServiceProvider.GetRequiredService<ActivityLog>().Lines);
Console.WriteLine(log);

// The build server compares the behaviors that ran, so a silently skipped one fails the build.
const string Expected = """
    GetPrice started
    GetPrice finished
    PlaceOrder started
    OrderPlaced delivered
    billing: order 1 is open
    audit: PlaceOrder succeeded
    PlaceOrder finished
    PlaceOrder started
    audit: PlaceOrder failed
    PlaceOrder finished
    SendInvoice started
    audit: SendInvoice succeeded
    SendInvoice finished
    CloseDay started
    audit: CloseDay succeeded
    CloseDay finished
    ListPrices returned 2 items
    """;
return log == Expected.ReplaceLineEndings("\n") ? 0 : 1;
