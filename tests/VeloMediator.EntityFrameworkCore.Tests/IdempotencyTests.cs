using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class IdempotencyTests(Databases databases)
{
    private static Task<Result<int>> Count(int call, ShopContext db)
    {
        db.Orders.Add(new Order { Product = "pen" });
        return Task.FromResult<Result<int>>(call);
    }

    [Theory, OnBothServers]
    public async Task A_repetition_gets_the_same_answer(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Work = static (call, db, _, _) => Count(call, db);
        Assert.Equal(1, (await shop.Send(new WorkOnce("key", "x"))).Value);
        Assert.Equal(1, (await shop.Send(new WorkOnce("key", "x"))).Value);
        Assert.Equal(1, await shop.Orders());
        Assert.Equal(2, (await shop.Send(new WorkOnce("other", "x"))).Value);
        Assert.Equal(3, (await shop.Send(new WorkOnce("KEY", "x"))).Value); // SQL Server ignores case by default; a key does not
        Assert.Equal(4, (await shop.Send(new WorkOnce("key", "x"), user: "Ada")).Value);
        Assert.Equal(5, (await shop.Send(new WorkOnce("key", "x"), user: null)).Value);
        Assert.Equal(6, (await shop.Send(new WorkOnce("key", "x"), user: "")).Value);
    }

    [Theory, OnBothServers]
    public async Task The_same_key_with_other_content_is_a_conflict(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await shop.Send(new WorkOnce("key", "x"));
        var failure = (await shop.Send(new WorkOnce("key", "y"))).Failure!;
        Assert.Equal((FailureKind.Conflict, "idempotency.key-reused"), (failure.Kind, failure.Code));
        Assert.Equal(1, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task A_command_that_failed_may_be_sent_again(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Work = static (call, db, _, _) => call switch
        {
            1 => Task.FromResult<Result<int>>(new Failure(FailureKind.Conflict, "no", "No.")),
            2 => throw new InvalidOperationException(),
            _ => Count(call, db),
        };
        Assert.Equal("no", (await shop.Send(new WorkOnce("key", "x"))).Failure!.Code);
        await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new WorkOnce("key", "x")));
        Assert.Equal(3, (await shop.Send(new WorkOnce("key", "x"))).Value);
        Assert.Equal(3, (await shop.Send(new WorkOnce("key", "x"))).Value);
    }

    [Theory, OnBothServers]
    public async Task Of_simultaneous_requests_only_one_runs(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await using var other = Shop.Open(server, shop.Connection);
        foreach (var s in (Shop[])[shop, other])
        {
            s.Script.Work = static async (_, db, _, ct) =>
            {
                await Task.Delay(300, ct); // long enough for all others to arrive
                return await Count(7, db);
            };
        }

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => (i % 2 == 0 ? shop : other).Send(new WorkOnce("key", "x"))));
        Assert.All(answers, static a => Assert.Equal(7, a.Value));
        Assert.Equal(1, shop.Script.Calls + other.Script.Calls);
        Assert.Equal(1, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task Requests_with_other_keys_do_not_wait(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var gate = new TaskCompletionSource();
        shop.Script.Work = async (call, db, _, _) =>
        {
            if (call == 1)
            {
                await gate.Task;
            }

            return await Count(call, db);
        };
        var slow = shop.Send(new WorkOnce("a", "x"));
        await Shop.Until(() => Task.FromResult(shop.Script.Calls == 1));
        for (var i = 0; i < 10; i++)
        {
            await shop.Send(new WorkOnce($"b{i}", "x")).WaitAsync(TimeSpan.FromSeconds(10), Shop.Token);
        }

        gate.SetResult();
        Assert.Equal(1, (await slow).Value);
    }

    [Fact]
    public async Task The_same_command_twice_in_one_transaction_has_no_answer_yet()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        shop.Script.Work = static async (call, _, services, ct) => call == 1 ? await services.GetRequiredService<ISender>().Send(new WorkOnce("key", "x"), ct) : 1;
        var failure = (await shop.Send(new WorkOnce("key", "x"))).Failure!;
        Assert.Equal((FailureKind.Unavailable, "idempotency.in-progress"), (failure.Kind, failure.Code));
        Assert.Equal(1, shop.Script.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("long")]
    public async Task A_missing_or_endless_key_is_refused(string? key)
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        var failure = (await shop.Send(new WorkOnce(key == "long" ? new string('x', 201) : key!, "x"))).Failure!;
        Assert.Equal((FailureKind.Validation, "idempotency.key-invalid"), (failure.Kind, failure.Code));
        Assert.Equal(0, shop.Script.Calls);
    }

    [Fact]
    public async Task A_response_that_cannot_be_read_again_is_noticed_the_first_time()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        Assert.Contains("JsonConverter", (await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new WorkOnceBadly("key")))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_transaction_it_refuses_to_work()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, withTransactions: false);
        Assert.Contains("Add TransactionBehavior before it", (await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new WorkOnce("key", "x")))).Message, StringComparison.Ordinal);
        Assert.Equal(1, (await shop.Send(new Work("x"))).Value); // other commands are left alone
    }
}
