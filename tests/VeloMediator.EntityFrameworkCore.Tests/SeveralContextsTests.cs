using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

/// <summary>The project of the tests is a second module with a database of its own.</summary>
[MediatorModule]
public sealed partial class BillingModule;

public sealed class BillingContext(DbContextOptions<BillingContext> options) : DbContext(options)
{
    public DbSet<Bill> Bills => Set<Bill>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables();
}

public sealed class Bill
{
    public int Id { get; private set; }

    public required string Text { get; init; }
}

public sealed record WriteBill(string Text) : ICommand<int>;

internal sealed class WriteBillHandler(BillingContext db) : IRequestHandler<WriteBill, int>
{
    public ValueTask<int> Handle(WriteBill request, CancellationToken cancellationToken)
    {
        db.Bills.Add(new Bill { Text = request.Text });
        return new(request.Text.Length == 0 ? throw new InvalidOperationException() : db.Database.CurrentTransaction is null ? 0 : 1);
    }
}

internal sealed class BillConfirmedOrder(BillingContext db) : INotificationHandler<OrderConfirmed>
{
    public ValueTask Handle(OrderConfirmed notification, CancellationToken cancellationToken)
    {
        db.Bills.Add(new Bill { Text = notification.Product });
        return default;
    }
}

public sealed class SeveralContextsTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IHost Create(string shop, string billing, bool assigned = true)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<Script>().AddScoped<CurrentUser>();
        builder.Services.AddDbContext<ShopContext>(o => o.UseNpgsql(shop));
        builder.Services.AddDbContextPool<BillingContext>(o => o.UseNpgsql(billing), 1);
        builder.Services.AddMediatorDatabase<ShopContext>(o => (assigned ? o.ForProjectOf<ShopModule>() : o).PollingInterval = TimeSpan.FromMilliseconds(100));
        builder.Services.AddMediatorDatabase<BillingContext>(o => (assigned ? o.ForProjectOf<BillingModule>() : o).PollingInterval = TimeSpan.FromMilliseconds(100));
        builder.Services.AddMediator(static m => m.AddModule<ShopModule>().AddModule<BillingModule>().AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(IdempotencyBehavior<,>)));
        return builder.Build();
    }

    private static async Task<T> InScope<T>(IHost app, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private static Task<string[]> Bills(IHost app)
        => InScope(app, static p => p.GetRequiredService<BillingContext>().Bills.Select(static b => b.Text).OrderBy(static t => t).ToArrayAsync(Token));

    [Fact]
    public async Task Each_project_works_with_its_own_context()
    {
        var billing = new Npgsql.NpgsqlConnectionStringBuilder(await databases.Create(Server.PostgreSql));
        billing.Database += "_billing";
        using var app = Create(await databases.Create(Server.PostgreSql), billing.ConnectionString);
        await InScope(app, static p => p.GetRequiredService<BillingContext>().Database.EnsureCreatedAsync(Token));
        await app.StartAsync(Token);

        app.Services.GetRequiredService<Script>().Work = static (_, db, _, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderConfirmed("pen")));
            return Task.FromResult<Result<int>>(1);
        };
        await InScope(app, static async p => await p.GetRequiredService<ISender>().Send(new Work("x"), Token));

        // A message from the outbox of the shop, and a handler that saves into the database of billing, together with its inbox entry.
        await Shop.Until(async () => await InScope(app, static p => p.GetRequiredService<ShopContext>().Outbox.AllAsync(static e => e.DeliveredAt != null, Token)));
        Assert.Equal(["pen"], await Bills(app));
        Assert.Equal(1, await InScope(app, static p => p.GetRequiredService<BillingContext>().Set<InboxEntry>().CountAsync(Token)));
        Assert.Equal(2, await InScope(app, static p => p.GetRequiredService<ShopContext>().Set<InboxEntry>().CountAsync(Token)));

        // This context comes from a pool of one, so the same object is used again after a failure.
        Assert.Equal(1, await InScope(app, static async p => await p.GetRequiredService<ISender>().Send(new WriteBill("a"), Token)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => InScope(app, static async p => await p.GetRequiredService<ISender>().Send(new WriteBill(""), Token)));
        Assert.Equal(1, await InScope(app, static async p => await p.GetRequiredService<ISender>().Send(new WriteBill("b"), Token)));
        Assert.Equal(["a", "b", "pen"], await Bills(app));
        await app.StopAsync(Token);
    }

    [Fact]
    public async Task Without_an_assignment_the_command_is_refused()
    {
        using var app = Create("Host=nowhere", "Host=nowhere", assigned: false);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InScope(app, static async p => await p.GetRequiredService<ISender>().Send(new WriteBill("a"), Token)));
        Assert.Contains("ForProjectOf", error.Message, StringComparison.Ordinal);
    }

    public sealed class NoTablesContext(DbContextOptions<NoTablesContext> options) : DbContext(options);

    [Fact]
    public async Task A_context_without_the_tables_is_explained()
    {
        await using var provider = new ServiceCollection().AddDbContext<NoTablesContext>(static o => o.UseNpgsql("Host=nowhere")).AddMediatorDatabase<NoTablesContext>().BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NoTablesContext>();
        Assert.Contains("AddMediatorTables", Assert.Throws<InvalidOperationException>(() => db.AddToOutbox(new OrderConfirmed("x"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Registering_a_context_twice_is_an_error()
        => Assert.Throws<InvalidOperationException>(static () => new ServiceCollection().AddMediatorDatabase<ShopContext>().AddMediatorDatabase<ShopContext>());

    [Fact]
    public void Impossible_settings_are_an_error()
    {
        foreach (var wrong in (Action<MediatorDatabaseOptions>[])[static o => o.Parallelism = 0, static o => o.MaxAttempts = 0, static o => o.PollingInterval = default, static o => o.Lease = default, static o => o.MaxRetryDelay = default, static o => o.RetryDelay = -TimeSpan.FromSeconds(1)])
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ServiceCollection().AddMediatorDatabase<ShopContext>(wrong));
        }
    }
}
