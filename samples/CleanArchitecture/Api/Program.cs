using Shop.Catalog;
using Shop.Orders.Application;
using Shop.Orders.Infrastructure;
using Shop.Kernel;
using VeloMediator;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddCatalog();
builder.Services.AddOrders(builder.Configuration.GetConnectionString("Orders") ?? "Data Source=orders.db");
builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddModule<CatalogModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>)));

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    // For the sample only. A real application runs its migrations before it starts.
    await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureCreatedAsync();
}

app.UseExceptionHandler();
app.MapControllers();
await app.RunAsync();

public partial class Program;
