using Shop.Catalog;
using Shop.Orders.Application;
using Shop.Orders.Infrastructure;
using Shop.Kernel;
using VeloMediator;
using VeloMediator.AspNetCore;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;
using Shop.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddMediatorProblemDetails();
builder.Services.AddHybridCache();
builder.Services.AddHttpRequestUser(); // the sample has no sign-in, so there is nobody yet
builder.Services.AddSingleton<IAuditWriter, AuditToLog>();
builder.Services.AddCatalog();
builder.Services.AddOrders(builder.Configuration.GetConnectionString("Orders") ?? "Data Source=orders.db");
builder.Services.AddOrdersValidators();
builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddModule<CatalogModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))
    .AddBehavior(typeof(AuditBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(CachingBehavior<,>))
    .AddBehavior(typeof(ResilienceBehavior<,>))
    .AddBehavior(typeof(TransactionBehavior<,>)));

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    // For the sample only. A real application runs its migrations before it starts.
    await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureCreatedAsync();
}

app.UseExceptionHandler();
app.UseStaticFiles();
app.MapControllers();
await app.RunAsync();

public partial class Program;
