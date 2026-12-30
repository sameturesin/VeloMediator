using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class AuditTableTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceProvider Create(Server server, string connection) => new ServiceCollection()
        .AddLogging().AddSingleton<Script>().AddScoped<CurrentUser>().AddScoped<IRequestUser>(static p => p.GetRequiredService<CurrentUser>())
        .AddDbContext<ShopContext>(o => _ = server == Server.SqlServer ? o.UseSqlServer(connection) : o.UseNpgsql(connection))
        .AddMediatorDatabase<ShopContext>()
        .AddAuditWriter<ShopContext>()
        .AddMediator(static m => m.AddModule<ShopModule>().AddBehavior(typeof(AuditBehavior<,>)).AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(IdempotencyBehavior<,>)))
        .BuildServiceProvider(validateScopes: true);

    [Theory, OnBothServers]
    public async Task Successful_and_failed_commands_are_in_the_table(Server server)
    {
        await using var app = Create(server, await databases.Create(server));
        var script = app.GetRequiredService<Script>();
        await using var scope = app.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().GroupId = "math";
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        await sender.Send(new Work("secret"), Token);
        script.Work = static async (call, db, _, ct) =>
        {
            db.Orders.Add(new Order { Product = "lost" });
            await db.SaveChangesAsync(ct);
            return call == 2 ? new Failure(FailureKind.Conflict, "shop.closed", "secret") : throw new InvalidOperationException("secret");
        };
        await sender.Send(new Work("secret"), Token);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sender.Send(new Work("secret"), Token));

        var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
        var entries = await db.Set<AuditTableEntry>().AsNoTracking().OrderBy(static e => e.StartedAt).ToArrayAsync(Token);
        Assert.Equal(
            [(AuditOutcome.Succeeded, null), (AuditOutcome.Failed, "shop.closed"), (AuditOutcome.Failed, "System.InvalidOperationException")],
            entries.Select(static e => (e.Outcome, e.Reason)));
        Assert.All(entries, static e =>
        {
            Assert.Equal(("VeloMediator.EntityFrameworkCore.TestApp.Work", "ada", "math"), (e.Command, e.UserId, e.GroupId));
            Assert.InRange(e.DurationMilliseconds, 0.001, 60_000);
            Assert.InRange(e.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
        });
        Assert.Equal(1, await db.Orders.CountAsync(Token)); // what the failed commands had saved is gone, their entries are not
        Assert.Equal(1, await db.Set<AuditTableEntry>().CountAsync(static e => e.Outcome == AuditOutcome.Succeeded, Token));
    }

    [Theory, OnBothServers]
    public async Task Other_times_and_long_names_can_be_stored(Server server)
    {
        await using var app = Create(server, await databases.Create(server));
        var at = new DateTimeOffset(2026, 1, 2, 3, 0, 0, TimeSpan.FromHours(3));
        await app.GetRequiredService<IAuditWriter>().Write(new(new string('x', 1000), new string('u', 450), null, at, TimeSpan.FromDays(2), AuditOutcome.Canceled, new string('r', 1000), null), Token);
        await using var scope = app.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<ShopContext>().Set<AuditTableEntry>().SingleAsync(Token);
        Assert.Equal((400, 450, 400, at, 172_800_000d), (entry.Command.Length, entry.UserId!.Length, entry.Reason!.Length, entry.StartedAt, entry.DurationMilliseconds));
    }

    [Theory, OnBothServers]
    public async Task Old_entries_are_deleted_only_when_asked_for(Server server)
    {
        var connection = await databases.Create(server);
        await using (var app = Create(server, connection))
        {
            var writer = app.GetRequiredService<IAuditWriter>();
            await writer.Write(new("old", null, null, DateTimeOffset.UtcNow.AddDays(-40), default, AuditOutcome.Succeeded, null, null), Token);
            await writer.Write(new("new", null, null, DateTimeOffset.UtcNow, default, AuditOutcome.Succeeded, null, null), Token);
        }

        static Task<string[]> Commands(Shop shop) => shop.Read(static db => db.Set<AuditTableEntry>().Select(static e => e.Command).ToArrayAsync(Token));
        await using (var keeping = Shop.Open(server, connection))
        {
            await keeping.Start();
            await Task.Delay(500, Token);
            Assert.Equal(2, (await Commands(keeping)).Length);
        }

        await using var cleaning = Shop.Open(server, connection, static o => o.KeepAudit = TimeSpan.FromDays(30));
        await cleaning.Start();
        await Shop.Until(async () => (await Commands(cleaning)) is ["new"]);
    }

    private sealed class Empty(DbContextOptions<Empty> options) : DbContext(options);

    [Fact]
    public async Task A_missing_table_is_explained()
    {
        await using var app = new ServiceCollection().AddDbContext<Empty>(static o => o.UseNpgsql("Host=nowhere")).AddAuditWriter<Empty>().BuildServiceProvider();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await app.GetRequiredService<IAuditWriter>().Write(new("x", null, null, default, default, default, null, null), Token));
        Assert.Contains("AddAuditTable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recurring_commands_without_a_table_stop_the_application()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<Empty>(static o => o.UseNpgsql("Host=nowhere")).AddMediatorDatabase<Empty>(static o => o.RunWorker = true).AddMediator(static m => m.AddModule<ShopModule>());
        builder.Services.AddRecurringCommand("x", "@daily", static _ => new Work("x"));
        using var host = builder.Build();
        var worker = host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Single(static s => s.GetType().Name == "RecurringWorker");
        await worker.StartAsync(Token);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.ExecuteTask!);
        Assert.Contains("AddRecurringCommandTable", exception.Message, StringComparison.Ordinal);
    }
}
