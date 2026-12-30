using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class TransactionTests(Databases databases)
{
    private static readonly Failure No = new(FailureKind.Conflict, "no", "No.");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory, OnBothServers]
    public async Task A_successful_command_is_saved_and_committed(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        Assert.Equal(1, (await shop.Send(new Work("x"))).Value);
        Assert.Equal(1, await shop.Orders());
        Assert.Equal(0, await shop.Send(new Look())); // a query has no transaction
    }

    [Theory, OnBothServers]
    public async Task A_failed_command_leaves_nothing_behind(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await using var scope = shop.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        shop.Script.Work = static async (call, db, _, ct) =>
        {
            db.Orders.Add(new Order { Product = "saved" }.Raise(new OrderPlaced("x")).Raise(new OrderConfirmed("x")));
            await db.SaveChangesAsync(ct);
            db.Orders.Add(new Order { Product = "only added" });
            return call == 1 ? No : call == 2 ? throw new InvalidOperationException() : 1;
        };
        Assert.Equal("no", (await sender.Send(new Work("x"), Token)).Failure!.Code);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sender.Send(new Work("x"), Token));
        Assert.Equal(0, await shop.Orders());
        Assert.Empty(await shop.Notes());
        Assert.Empty(await shop.Outbox());

        // The same scope, so the same context: nothing of the failed commands may come back.
        await sender.Send(new Work("x"), Token);
        Assert.Equal(2, await shop.Orders());
        Assert.Single(await shop.Outbox());
    }

    [Theory, OnBothServers]
    public async Task A_command_inside_another_one_shares_its_transaction(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Inside = static (db, _) =>
        {
            db.Orders.Add(new Order { Product = "inner" }.Raise(new OrderPlaced("inner")));
            return Task.FromResult<Result<int>>(1);
        };
        shop.Script.Work = static async (call, db, services, ct) =>
        {
            db.Orders.Add(new Order { Product = "outer" });
            await services.GetRequiredService<ISender>().Send(new WorkInside("x"), ct);
            return call == 1 ? No : 1;
        };
        await shop.Send(new Work("x"));
        Assert.Equal(0, await shop.Orders());
        await shop.Send(new Work("x"));
        Assert.Equal(2, await shop.Orders());
        Assert.Equal(["placed inner"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task A_failed_command_inside_another_one_is_never_committed(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Inside = static async (db, ct) =>
        {
            db.Orders.Add(new Order { Product = "inner" });
            await db.SaveChangesAsync(ct);
            return No;
        };
        shop.Script.Work = static async (call, _, services, ct) =>
        {
            var inner = await services.GetRequiredService<ISender>().Send(new WorkInside("x"), ct);
            return call == 1 ? inner : 1;
        };
        Assert.Equal("no", (await shop.Send(new Work("x"))).Failure!.Code); // passed on
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new Work("x"))); // ignored
        Assert.Contains("inside this command failed", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task A_transaction_of_the_application_is_joined_and_left_open(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await shop.Read(async db =>
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                await db.GetInfrastructureServices().GetRequiredService<ISender>().Send(new Work("x"), Token);
                Assert.NotNull(db.Database.CurrentTransaction);
                await transaction.RollbackAsync(Token);
            });
            return 0;
        });
        Assert.Equal(0, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task After_a_lost_connection_the_command_starts_from_the_beginning(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Work = async (call, db, _, ct) =>
        {
            Assert.Empty(db.ChangeTracker.Entries());
            db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderPlaced("pen")).Raise(new OrderConfirmed("pen")));
            await db.SaveChangesAsync(ct);
            if (call == 1)
            {
                await shop.Kill(db);
            }

            db.Orders.Add(new Order { Product = "ink" });
            await db.SaveChangesAsync(ct);
            return call;
        };
        Assert.Equal(2, (await shop.Send(new Work("x"))).Value);
        Assert.Equal(2, await shop.Orders());
        Assert.Equal(["placed pen"], await shop.Notes());
        Assert.Single(await shop.Outbox());
    }

    [Theory, OnBothServers]
    public async Task The_victim_of_a_deadlock_runs_again(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await shop.Send(new Work("first"));
        await shop.Send(new Work("second"));
        using var both = new Barrier(2);
        shop.Script.Work = async (call, db, _, ct) =>
        {
            // Two commands change the same two rows in opposite order.
            int[] order = call == 3 ? [1, 2] : [2, 1];
            await db.Orders.Where(o => o.Id == order[0]).ExecuteUpdateAsync(static s => s.SetProperty(static o => o.Product, static o => o.Product + "!"), ct);
            if (call <= 4)
            {
                await Task.Run(both.SignalAndWait, ct);
            }

            await db.Orders.Where(o => o.Id == order[1]).ExecuteUpdateAsync(static s => s.SetProperty(static o => o.Product, static o => o.Product + "!"), ct);
            return 1;
        };
        await Task.WhenAll(shop.Send(new Work("a")), shop.Send(new Work("b")));
        Assert.Equal(5, shop.Script.Calls); // one of them needed a second attempt
        Assert.Equal(["pen!!", "pen!!"], await shop.Read(static db => db.Orders.Select(static o => o.Product).ToArrayAsync(Token)));
    }

    [Theory, OnBothServers]
    public async Task A_connection_that_is_lost_during_the_commit_does_not_repeat_the_command(Server server)
    {
        Shop? shop = null;
        await using var created = shop = await Shop.Create(databases, server, context: o => o.AddInterceptors(new BeforeCommit(db => shop!.Kill(db))));
        await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => shop.Send(new Work("x")));
        Assert.Equal(1, shop.Script.Calls);
        Assert.Equal(0, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task Work_after_the_commit_waits_for_the_outer_command(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        List<string> events = [];
        shop.Script.Work = async (call, db, services, ct) =>
        {
            var transaction = services.GetRequiredService<ICurrentTransaction>();
            Assert.True(transaction.IsOpen);
            transaction.AfterCommit(async () => events.Add($"{call}: {await shop.Orders()} saved, open: {transaction.IsOpen}"));
            db.Orders.Add(new Order { Product = "outer" });
            await services.GetRequiredService<ISender>().Send(new WorkInside("x"), ct);
            events.Add($"{call}: inner is done");
            return call == 1 ? No : 1;
        };
        await shop.Send(new Work("x")); // fails, so its work is forgotten
        await shop.Send(new Work("x"));
        Assert.Equal(["1: inner is done", "2: inner is done", "2: 1 saved, open: False"], events);

        await using var scope = shop.Services.CreateAsyncScope();
        var outside = scope.ServiceProvider.GetRequiredService<ICurrentTransaction>();
        Assert.False(outside.IsOpen);
        Assert.Throws<InvalidOperationException>(() => outside.AfterCommit(static () => Task.CompletedTask));
    }

    [Theory, OnBothServers]
    public async Task Work_of_an_attempt_that_was_lost_is_forgotten(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        List<int> done = [];
        shop.Script.Work = async (call, db, services, ct) =>
        {
            services.GetRequiredService<ICurrentTransaction>().AfterCommit(() =>
            {
                done.Add(call);
                return Task.CompletedTask;
            });
            if (call == 1)
            {
                await shop.Kill(db);
            }

            db.Orders.Add(new Order { Product = "pen" });
            await db.SaveChangesAsync(ct);
            return call;
        };
        await shop.Send(new Work("x"));
        Assert.Equal([2], done);
    }

    [Theory, OnBothServers]
    public async Task When_nobody_knows_whether_it_was_committed_the_work_is_done(Server server)
    {
        // Clearing a cache too often is harmless. Forgetting it once is not.
        Shop? shop = null;
        await using var created = shop = await Shop.Create(databases, server, context: o => o.AddInterceptors(new BeforeCommit(db => shop!.Kill(db))));
        var done = 0;
        shop.Script.Work = (_, db, services, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" });
            services.GetRequiredService<ICurrentTransaction>().AfterCommit(() => Task.FromResult(++done));
            return Task.FromResult<Result<int>>(1);
        };
        await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => shop.Send(new Work("x")));
        Assert.Equal(1, done);
    }

    [Theory, OnBothServers]
    public async Task An_error_after_the_commit_neither_repeats_the_command_nor_stops_the_other_work(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var done = 0;
        shop.Script.Work = (_, db, services, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" });
            var transaction = services.GetRequiredService<ICurrentTransaction>();
            transaction.AfterCommit(static () => throw new TimeoutException());
            transaction.AfterCommit(() => Task.FromResult(++done));
            return Task.FromResult<Result<int>>(1);
        };
        await Assert.ThrowsAsync<TimeoutException>(() => shop.Send(new Work("x")));
        Assert.Equal((1, 1, 1), (shop.Script.Calls, await shop.Orders(), done));
    }

    [Theory, OnBothServers]
    public async Task A_cancellation_takes_everything_back(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        using var source = new CancellationTokenSource();
        shop.Script.Work = async (_, db, _, ct) =>
        {
            db.Orders.Add(new Order { Product = "pen" });
            await db.SaveChangesAsync(ct);
            await source.CancelAsync();
            return 1;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shop.Send(new Work("x"), cancellationToken: source.Token));
        Assert.Equal(0, await shop.Orders());
    }

    private sealed class BeforeCommit(Func<ShopContext, Task> run) : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            await run((ShopContext)eventData.Context!);
            return result;
        }
    }
}

/// <summary>Runs a test once for each database server.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OnBothServersAttribute : Xunit.v3.DataAttribute
{
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(System.Reflection.MethodInfo testMethod, Xunit.Sdk.DisposalTracker disposalTracker)
        => new([new TheoryDataRow<Server>(Server.SqlServer), new TheoryDataRow<Server>(Server.PostgreSql)]);

    public override bool SupportsDiscoveryEnumeration() => true;
}

internal static class ContextServices
{
    /// <summary>The scope that the context was created in.</summary>
    public static IServiceProvider GetInfrastructureServices(this DbContext context)
        => Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions>(context)
            .FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()!.ApplicationServiceProvider!;
}
