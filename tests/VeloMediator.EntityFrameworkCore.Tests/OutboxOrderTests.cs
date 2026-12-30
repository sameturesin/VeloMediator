using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

/// <summary>Messages with an ordering key.</summary>
public sealed class OutboxOrderTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<int> Add(Shop shop, params IOutboxMessage[] messages) => shop.Read(db =>
    {
        Array.ForEach(messages, m => db.AddToOutbox(m));
        return db.SaveChangesAsync(Token);
    });

    [Theory, OnBothServers]
    public async Task Messages_with_the_same_key_never_overtake_each_other(Server server)
    {
        await using var first = await Shop.Create(databases, server, static o => o.Parallelism = 6);
        await using var second = Shop.Open(server, first.Connection, static o => o.Parallelism = 6);
        var handled = new ConcurrentQueue<StockChanged>();
        var tries = new ConcurrentDictionary<StockChanged, int>();
        first.Script.Stock = second.Script.Stock = async (e, _, ct) =>
        {
            await Task.Delay(e.Number % 3, ct);
            if (e.Number % 7 == 3 && tries.AddOrUpdate(e, 1, static (_, n) => n + 1) == 1)
            {
                throw new InvalidOperationException();
            }

            handled.Enqueue(e);
        };

        // Some before the workers run and in one save, the others one by one from both servers.
        string[] products = ["pen", "ink", "Mine's \"best\""];
        await Add(first, [.. Enumerable.Range(0, 20).SelectMany(n => products.Select(p => new StockChanged(p, n)))]);
        await Task.WhenAll(first.Start(), second.Start());
        await Task.WhenAll(products.Select(async p =>
        {
            for (var n = 20; n < 30; n++)
            {
                await Add(n % 2 == 0 ? first : second, new StockChanged(p, n));
            }
        }));
        await Shop.Until(async () => (await first.Outbox()).All(static e => e.DeliveredAt is not null));
        Assert.All(products, p => Assert.Equal(Enumerable.Range(0, 30), handled.Where(e => e.Product == p).Select(static e => e.Number)));
    }

    [Theory, OnBothServers]
    public async Task A_message_that_was_given_up_holds_back_only_its_own_key(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => (o.MaxAttempts, o.RunWorker) = (1, false));
        shop.Script.Stock = static (e, services, _) =>
        {
            ((ShopContext)services.GetService(typeof(ShopContext))!).Notes.Add(new Note { Text = $"{e.Product} {e.Number}" });
            return e is { Product: "pen", Number: 1 or 2 } ? throw new InvalidOperationException() : Task.CompletedTask;
        };
        await Add(shop, new StockChanged("pen", 1), new StockChanged("pen", 2), new StockChanged("pen", 3), new StockChanged("ink", 1), new OrderConfirmed("x"));
        var error = await Assert.ThrowsAsync<AggregateException>(() => shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Single(error.InnerExceptions);
        Assert.Equal(["ink 1", "mail x", "print x"], await shop.Notes());

        // Somebody decides: the first one is not needed, the second one is tried again.
        async Task<Guid> GivenUp() => (await shop.Outbox()).Single(static e => e.GivenUpAt is not null).Id;
        var one = await GivenUp();
        Assert.True(await shop.Read(db => db.CancelOutboxMessageAsync(one, Token)));
        await Assert.ThrowsAsync<AggregateException>(() => shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        shop.Script.Stock = new Script().Stock;
        var two = await GivenUp();
        Assert.True(await shop.Read(db => db.RetryOutboxMessageAsync(two, Token)));
        Assert.Equal(2, await shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Equal(["ink 1", "mail x", "pen 2", "pen 3", "print x"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task The_next_message_does_not_wait_for_the_next_poll(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.PollingInterval = TimeSpan.FromHours(1));
        await Add(shop, [.. Enumerable.Range(0, 5).Select(static n => new StockChanged("pen", n))]);
        await shop.Start();
        await Shop.Until(async () => (await shop.Outbox()).All(static e => e.DeliveredAt is not null));
    }

    [Theory, OnBothServers]
    public async Task A_command_that_is_still_running_does_not_stop_the_worker(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        shop.Script.Work = async (_, db, _, ct) =>
        {
            db.AddToOutbox(new StockChanged("pen", 1));
            await db.SaveChangesAsync(ct);
            await Add(shop, new StockChanged("pen", 2), new StockChanged("ink", 1), new OrderConfirmed("x"));
            await shop.Services.DeliverOutboxAsync(cancellationToken: ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Contains("ink 1", await shop.Notes());
            return 1;
        };
        await shop.Send(new Work("x"));
        await shop.Services.DeliverOutboxAsync(cancellationToken: Token);
        Assert.Equal(["ink 1", "mail x", "pen 1", "pen 2", "print x"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task Events_of_entities_and_synchronous_saves_keep_their_order_too(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        await shop.Read(static db =>
        {
            db.Orders.Add(new Order { Product = "x" }.Raise(new StockChanged("pen", 1)).Raise(new StockChanged("pen", 2)));
            db.SaveChanges();
            db.AddToOutbox(new StockChanged("pen", 3));
            return Task.FromResult(db.SaveChanges());
        });
        List<int> order = [];
        shop.Script.Stock = (e, _, _) =>
        {
            order.Add(e.Number);
            return Task.CompletedTask;
        };
        await shop.Services.DeliverOutboxAsync(cancellationToken: Token);
        Assert.Equal([1, 2, 3], order);
        Assert.Equal("""{"Product":"pen","Number":1}""", (await shop.Outbox()).OrderBy(static e => e.Position).First().Payload);
    }

    /// <summary>
    /// The statistics say here that almost every row belongs to the key, so reading the table from the start looks cheap to PostgreSQL. It did
    /// that again for each waiting message.
    /// </summary>
    [Fact]
    public async Task PostgreSql_finds_the_earlier_messages_by_index_also_with_old_statistics()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.RunWorker = false);
        await Add(shop, [.. Enumerable.Range(0, 2000).Select(static n => new StockChanged("pen", n))]);
        await shop.Read(static db => db.Database.ExecuteSqlRawAsync("ANALYZE", Token));
        await shop.Read(static db => db.Set<OutboxEntry>().ExecuteDeleteAsync(Token));
        await Add(shop, [.. Enumerable.Range(0, 2000).Select(static n => new StockChanged($"ink {n % 100}", n))]);

        // The statement of a worker, as it is sent.
        string? statement = null;
        using (DiagnosticListener.AllListeners.Subscribe(new Observer<DiagnosticListener>(l =>
        {
            if (l.Name == DbLoggerCategory.Name)
            {
                l.Subscribe(new Observer<KeyValuePair<string, object?>>(e =>
                {
                    if (e.Value is CommandEventData { Command.CommandText: var text } && text.Contains("SKIP LOCKED", StringComparison.Ordinal))
                    {
                        statement = text;
                    }
                }));
            }
        })))
        {
            await using var empty = await Shop.Create(databases, Server.PostgreSql, static o => o.RunWorker = false);
            await empty.Services.DeliverOutboxAsync(cancellationToken: Token);
        }

        var plan = await shop.Read(async db =>
        {
            await db.Database.OpenConnectionAsync(Token);
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"EXPLAIN {statement!.Replace("@p0", "16", StringComparison.Ordinal)}";
            await using var reader = await command.ExecuteReaderAsync(Token);
            List<string> lines = [];
            while (await reader.ReadAsync(Token))
            {
                lines.Add(reader.GetString(0));
            }

            return string.Join('\n', lines);
        });
        Assert.Contains("\"IX_OutboxMessages_OrderingKey_DeliveredAt_Position\"", plan, StringComparison.Ordinal);
    }

    private sealed class Observer<T>(Action<T> next) : IObserver<T>
    {
        public void OnNext(T value) => next(value);

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }

    [Fact]
    public async Task Keys_and_times_that_cannot_work_are_an_error_at_once()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        await shop.Read(static db =>
        {
            Assert.Throws<ArgumentException>(() => db.AddToOutbox(new StockChanged("", 1)));
            Assert.Throws<ArgumentException>(() => db.AddToOutbox(new StockChanged(new string('x', 201), 1)));
            Assert.Throws<ArgumentException>(() => db.AddToOutbox(new StockChanged("pen", 1), DateTimeOffset.UtcNow));
            Assert.Empty(db.ChangeTracker.Entries());
            return Task.FromResult(0);
        });
    }
}
