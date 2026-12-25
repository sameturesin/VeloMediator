using Microsoft.EntityFrameworkCore;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class DomainEventTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Func<int, ShopContext, IServiceProvider, CancellationToken, Task<Result<int>>> Raise(params INotification[] events) => (_, db, _, _) =>
    {
        var order = new Order { Product = "pen" };
        Array.ForEach(events, e => order.Raise(e));
        db.Orders.Add(order);
        return Task.FromResult<Result<int>>(1);
    };

    [Theory, OnBothServers]
    public async Task A_handler_that_fails_takes_the_command_with_it(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Work = Raise(new OrderPlaced("pen"));
        shop.Script.Placed = static (_, _, _) => throw new InvalidOperationException("no");
        await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new Work("x")));
        Assert.Equal(0, await shop.Orders());
    }

    [Theory, OnBothServers]
    public async Task Events_of_event_handlers_are_published_too(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        shop.Script.Work = Raise(new OrderPlaced("a"));
        shop.Script.Placed = static async (e, db, ct) =>
        {
            db.Notes.Add(new Note { Text = e.Product });
            if (e.Product.Length < 3)
            {
                db.Orders.Add(new Order { Product = "more" }.Raise(new OrderPlaced(e.Product + "a")));
            }

            if (e.Product.Length == 2)
            {
                await db.SaveChangesAsync(ct); // allowed, although it is not needed
            }
        };
        await shop.Send(new Work("x"));
        Assert.Equal(["a", "aa", "aaa"], await shop.Notes());
        Assert.Equal(3, await shop.Orders());
    }

    [Fact]
    public async Task Events_without_an_end_are_an_error()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        shop.Script.Work = Raise(new OrderPlaced("a"));
        shop.Script.Placed = static (e, db, _) =>
        {
            db.Orders.Add(new Order { Product = "more" }.Raise(e));
            return Task.CompletedTask;
        };
        Assert.Contains("again and again", (await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new Work("x")))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_event_must_say_when_it_is_published()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        shop.Script.Work = Raise(new Undecided());
        Assert.Contains("either an IDomainEvent", (await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new Work("x")))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Outside_of_a_command_only_outbox_messages_are_allowed()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        await shop.Read(static async db =>
        {
            db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderConfirmed("pen")));
            return await db.SaveChangesAsync(Token);
        });
        Assert.Single(await shop.Outbox());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Read(static async db =>
        {
            db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderPlaced("pen")));
            return await db.SaveChangesAsync(Token);
        }));
        Assert.Contains("outside of a command", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, await shop.Orders());
    }

    [Fact]
    public async Task The_synchronous_SaveChanges_stores_messages_but_cannot_wait_for_handlers()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        shop.Script.Work = static (call, db, _, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" }.Raise(call == 1 ? new OrderConfirmed("pen") : new OrderPlaced("pen")));
#pragma warning disable CA1849 // The point of this test.
            db.SaveChanges();
#pragma warning restore CA1849
            return Task.FromResult<Result<int>>(1);
        };
        await shop.Send(new Work("x"));
        Assert.Single(await shop.Outbox());
        Assert.Contains("SaveChangesAsync", (await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Send(new Work("x")))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_context_that_was_not_prepared_is_explained()
    {
        await using var db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql("Host=nowhere").Options);
        Assert.Contains("AddMediatorDatabase", Assert.Throws<InvalidOperationException>(() => db.AddToOutbox(new OrderConfirmed("x"))).Message, StringComparison.Ordinal);
    }
}
