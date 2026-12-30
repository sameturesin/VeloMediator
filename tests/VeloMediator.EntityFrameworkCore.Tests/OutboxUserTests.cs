using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

/// <summary>The handlers of a stored message know who caused it.</summary>
public sealed class OutboxUserTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory, OnBothServers]
    public async Task The_user_reaches_the_handlers_and_the_messages_that_they_cause(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        List<string> seen = [];
        shop.Script.Work = static (_, db, services, _) =>
        {
            services.GetRequiredService<CurrentUser>().GroupId = "math";
            db.AddToOutbox(new StockChanged("pen", 1));
            return Task.FromResult<Result<int>>(1);
        };
        shop.Script.Stock = (e, services, _) =>
        {
            var user = services.GetRequiredService<IRequestUser>();
            seen.Add($"{e.Number} {user.UserId} {user.GroupId}");
            if (e.Number == 1)
            {
                services.GetRequiredService<ShopContext>().AddToOutbox(new StockChanged("pen", 2));
            }

            return Task.CompletedTask;
        };
        await shop.Send(new Work("x"), user: "grace");
        await shop.Services.DeliverOutboxAsync(cancellationToken: Token);
        Assert.Equal(["1 grace math", "2 grace math"], seen);
        Assert.All(await shop.Outbox(), static e => Assert.Equal(("grace", "math"), (e.UserId, e.GroupId)));

        // No version of an assembly, or the next release would not recognize what this one has handled.
        const string Handler = "VeloMediator.EntityFrameworkCore.TestApp.StockHandler`1[VeloMediator.EntityFrameworkCore.TestApp.StockChanged]";
        Assert.All(await shop.Read(static db => db.Set<InboxEntry>().ToArrayAsync(Token)), static e => Assert.Equal(Handler, e.Handler));
    }

    [Fact]
    public async Task Without_a_user_the_service_of_the_application_is_left_alone()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.RunWorker = false);
        shop.Script.Work = static (_, db, _, _) =>
        {
            db.AddToOutbox(new StockChanged("pen", 1));
            return Task.FromResult<Result<int>>(1);
        };
        string? seen = null;
        shop.Script.Stock = (_, services, _) =>
        {
            seen = services.GetRequiredService<IRequestUser>().UserId;
            return Task.CompletedTask;
        };
        await shop.Send(new Work("x"), user: null);
        await shop.Services.DeliverOutboxAsync(cancellationToken: Token);
        Assert.Equal("ada", seen); // the default of the test application
        Assert.Null(Assert.Single(await shop.Outbox()).UserId);
    }

    private sealed class Fixed : IRequestUser
    {
        public string? UserId => "ada";

        public string? GroupId => null;
    }

    [Fact]
    public async Task A_user_service_that_cannot_be_restored_is_explained_once()
    {
        var logs = new Logs();
        using var app = ShopApp.Create("PostgreSql", await databases.Create(Server.PostgreSql), static o => o.RunWorker = false, null, s => s.AddScoped<IRequestUser, Fixed>().AddSingleton<ILoggerProvider>(logs));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
            db.AddToOutbox(new OrderConfirmed("a")); // two handlers
            await db.SaveChangesAsync(Token);
            Assert.Equal("ada", (await db.Outbox.AsNoTracking().SingleAsync(Token)).UserId);
        }

        Assert.Equal(1, await app.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Contains("Fixed does not implement IRestorableRequestUser", Assert.Single(logs.Entries), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pooled_context_never_takes_the_user_from_the_root()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await using var provider = new ServiceCollection()
            .AddScoped<IRequestUser, Fixed>()
            .AddDbContextPool<ShopContext>(o => o.UseNpgsql(connection))
            .AddMediatorDatabase<ShopContext>()
            .BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
        db.AddToOutbox(new OrderConfirmed("a"));
        await db.SaveChangesAsync(Token);
        Assert.Null((await db.Outbox.AsNoTracking().SingleAsync(Token)).UserId);
    }
}
