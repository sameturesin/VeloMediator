using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OutboxSample;
using VeloMediator;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;

var connection = args.Length > 0 ? args[0] : "Host=localhost;Database=outbox_sample;Username=postgres;Password=postgres";
var builder = Host.CreateApplicationBuilder();
builder.Services.AddDbContext<PaymentsDb>(o => o.UseNpgsql(connection, npgsql => npgsql.EnableRetryOnFailure()));
builder.Services.AddMediatorDatabase<PaymentsDb>();
builder.Services.AddScoped<IRequestUser, OneUser>();
builder.Services.AddSingleton<Mailbox>();
builder.Services.AddMediator(m => m
    .AddModule<PaymentsModule>()
    .AddBehavior(typeof(TransactionBehavior<,>))
    .AddBehavior(typeof(IdempotencyBehavior<,>)));
builder.Logging.ClearProviders();
using var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<PaymentsDb>().Database;
    await database.EnsureDeletedAsync();
    await database.EnsureCreatedAsync(); // for the sample only; an application uses migrations
}

await app.StartAsync();

// The user presses the button twice. The browser sends the same key both times.
Console.WriteLine($"First answer:  payment {await Pay("key-1", 20)}");
Console.WriteLine($"Second answer: payment {await Pay("key-1", 20)}");

// This payment fails after it was added, so neither the payment nor its receipt exists.
try
{
    await Pay("key-2", -5);
}
catch (InvalidOperationException e)
{
    Console.WriteLine($"Refused:       {e.Message}");
}

Console.WriteLine($"Receipt:       {await app.Services.GetRequiredService<Mailbox>().First.WaitAsync(TimeSpan.FromSeconds(30))}");
await app.StopAsync();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDb>();
    Console.WriteLine($"In the database: {await db.Payments.CountAsync()} payment, {await db.History.CountAsync()} line of history, {await db.Set<OutboxEntry>().CountAsync()} message");
}

async Task<int> Pay(string key, decimal amount)
{
    await using var scope = app.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new MakePayment(key, amount));
}
