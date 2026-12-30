using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

/// <summary>Messages for later, the numbers for operators, and delivery without a worker.</summary>
public sealed class OutboxOperationsTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<int> Add(Shop shop, params IOutboxMessage[] messages) => shop.Read(db =>
    {
        Array.ForEach(messages, m => db.AddToOutbox(m));
        return db.SaveChangesAsync(Token);
    });

    private static Task<Guid> AddFor(Shop shop, IOutboxMessage message, DateTimeOffset deliverAt) => shop.Read(async db =>
    {
        var id = db.AddToOutbox(message, deliverAt);
        await db.SaveChangesAsync(Token);
        return id;
    });

    private static async Task<(int Waiting, int Running, int Retrying, int Scheduled, int GivenUp)> Count(Shop shop)
    {
        var s = await shop.Read(static db => db.GetOutboxStatusAsync(Token));
        return (s.Waiting, s.Running, s.Retrying, s.Scheduled, s.GivenUp);
    }

    [Theory, OnBothServers]
    public async Task A_message_for_later_waits_for_its_time(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        await shop.Start();
        await AddFor(shop, new OrderConfirmed("much later"), DateTimeOffset.UtcNow.AddHours(1));
        await AddFor(shop, new OrderConfirmed("past"), DateTimeOffset.MinValue);
        await Shop.Until(async () => (await shop.Notes()).Length == 2);
        Assert.Equal(["mail past", "print past"], await shop.Notes());

        // Nothing is said about how long the machine may take, only that the message never comes too early.
        var due = DateTimeOffset.UtcNow.AddSeconds(2).ToOffset(TimeSpan.FromHours(3)); // another offset is the same moment
        var id = await AddFor(shop, new OrderConfirmed("later"), due);
        await Shop.Until(async () => (await shop.Outbox()).Single(e => e.Id == id).DeliveredAt is not null);
        var delivered = (await shop.Outbox()).Single(e => e.Id == id).DeliveredAt;
        Assert.True(delivered >= due.AddSeconds(-1), $"{delivered} is before {due}"); // the clocks may differ a little
        Assert.Equal(["mail later", "mail past", "print later", "print past"], await shop.Notes());
        Assert.Equal((0, 0, 0, 1, 0), await Count(shop));
    }

    [Theory, OnBothServers]
    public async Task A_message_can_be_canceled_until_its_delivery_starts(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        var kept = await AddFor(shop, new OrderConfirmed("kept"), DateTimeOffset.UtcNow.AddHours(1));
        var canceled = await AddFor(shop, new OrderConfirmed("canceled"), DateTimeOffset.UtcNow.AddHours(1));
        Assert.True(await shop.Read(db => db.CancelOutboxMessageAsync(canceled, Token)));
        Assert.False(await shop.Read(db => db.CancelOutboxMessageAsync(canceled, Token)));

        // A command that fails takes its cancellation back too.
        shop.Script.Work = async (_, db, _, ct) =>
        {
            Assert.True(await db.CancelOutboxMessageAsync(kept, ct));
            return new Failure(FailureKind.Conflict, "no", "no");
        };
        await shop.Send(new Work("x"));
        Assert.Equal((0, 0, 0, 1, 0), await Count(shop));

        bool? whileRunning = null;
        shop.Script.Mail = async (_, _, ct) => whileRunning = await shop.Read(db => db.CancelOutboxMessageAsync(kept, ct));
        Assert.Equal(1, await shop.Services.DeliverOutboxAsync(DateTimeOffset.UtcNow.AddHours(2), Token));
        Assert.False(whileRunning);
        Assert.False(await shop.Read(db => db.CancelOutboxMessageAsync(kept, Token)));
        Assert.Equal(["print kept"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task Every_stored_message_has_a_known_identifier(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        var id = await shop.Read(async db =>
        {
            var stored = db.AddToOutbox(new OrderConfirmed("now"));
            await db.SaveChangesAsync(Token);
            return stored;
        });
        Assert.Equal(id, Assert.Single(await shop.Outbox()).Id);
        Assert.True(await shop.Read(db => db.CancelOutboxMessageAsync(id, Token)));
        Assert.Empty(await shop.Outbox());
    }

    [Theory, OnBothServers]
    public async Task The_status_counts_each_message_once(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => (o.RunWorker, o.MaxAttempts, o.RetryDelay, o.MaxRetryDelay) = (false, 1, TimeSpan.FromHours(1), TimeSpan.FromHours(1)));
        Assert.Equal((0, 0, 0, 0, 0), await Count(shop));
        Assert.Equal(TimeSpan.Zero, (await shop.Read(static db => db.GetOutboxStatusAsync(Token))).OldestWaiting);

        shop.Script.Mail = static (_, _, _) => throw new InvalidOperationException("secret");
        await Add(shop, new OrderConfirmed("given up"));
        await Assert.ThrowsAsync<AggregateException>(() => shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        await using (var patient = Shop.Open(server, shop.Connection, static o => (o.RunWorker, o.RetryDelay, o.MaxRetryDelay) = (false, TimeSpan.FromHours(1), TimeSpan.FromHours(1))))
        {
            patient.Script.Mail = shop.Script.Mail;
            await Add(patient, new OrderConfirmed("retrying"));
            await Assert.ThrowsAsync<AggregateException>(() => patient.Services.DeliverOutboxAsync(cancellationToken: Token));
        }

        (int, int, int, int, int)? during = null;
        shop.Script.Mail = async (_, _, _) => during = await Count(shop);
        await Add(shop, new OrderConfirmed("delivered"));
        await AddFor(shop, new OrderConfirmed("scheduled"), DateTimeOffset.UtcNow.AddHours(1));
        await shop.Services.DeliverOutboxAsync(cancellationToken: Token);
        Assert.Equal((0, 1, 1, 1, 1), during);

        await Add(shop, new OrderConfirmed("waiting"));
        await shop.Read(static db => db.Outbox.Where(static e => e.Payload.Contains("waiting")).ExecuteUpdateAsync(static s => s.SetProperty(static e => e.CreatedAt, static e => DateTimeOffset.UtcNow.AddMinutes(-10)), Token));
        Assert.Equal((1, 0, 1, 1, 1), await Count(shop));
        Assert.InRange((await shop.Read(static db => db.GetOutboxStatusAsync(Token))).OldestWaiting.TotalMinutes, 9.9, 11);
    }

    [Theory, OnBothServers]
    public async Task All_messages_that_were_given_up_can_be_revived_at_once(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => (o.RunWorker, o.MaxAttempts) = (false, 1));
        var mail = shop.Script.Mail;
        shop.Script.Mail = static (_, _, _) => throw new InvalidOperationException("secret");
        await Add(shop, new OrderConfirmed("a"), new OrderConfirmed("b"), new Unheard("c"));
        var error = await Assert.ThrowsAsync<AggregateException>(() => shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Equal(3, error.InnerExceptions.Count);
        Assert.Contains(error.InnerExceptions, static e => e.Message.Contains("shop.unheard.v1", StringComparison.Ordinal));
        Assert.Equal((0, 0, 0, 0, 3), await Count(shop));

        shop.Script.Mail = mail;
        Assert.Equal(0, await shop.Read(static db => db.RetryAllOutboxMessagesAsync("nothing.v1", Token)));
        Assert.Equal(2, await shop.Read(static db => db.RetryAllOutboxMessagesAsync("shop.order-confirmed.v1", Token)));
        Assert.Equal(2, await shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Equal(["mail a", "mail b", "print a", "print b"], await shop.Notes()); // print did not run again
        Assert.Equal(1, await shop.Read(static db => db.RetryAllOutboxMessagesAsync(cancellationToken: Token)));
    }

    [Theory, OnBothServers]
    public async Task Everything_is_delivered_on_demand_also_what_handlers_add(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        Assert.Equal(0, await shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        var mail = shop.Script.Mail;
        shop.Script.Mail = (e, db, ct) =>
        {
            if (e.Product == "first")
            {
                db.AddToOutbox(new OrderConfirmed("second"));
                db.AddToOutbox(new OrderConfirmed("tomorrow"), DateTimeOffset.UtcNow.AddDays(1));
            }

            return mail(e, db, ct);
        };
        await Add(shop, new OrderConfirmed("first"));
        Assert.Equal(2, await shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Equal(["mail first", "mail second", "print first", "print second"], await shop.Notes());
        Assert.Equal(1, await shop.Services.DeliverOutboxAsync(DateTimeOffset.UtcNow.AddDays(2), Token));
        Assert.Equal(6, (await shop.Notes()).Length);
    }

    [Theory, OnBothServers]
    public async Task A_message_that_schedules_itself_again_is_delivered_once_for_each_call(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.RunWorker = false);
        shop.Script.Mail = static (_, db, _) =>
        {
            db.AddToOutbox(new OrderConfirmed("daily"), DateTimeOffset.UtcNow.AddDays(1));
            return Task.CompletedTask;
        };
        await AddFor(shop, new OrderConfirmed("daily"), DateTimeOffset.UtcNow.AddDays(1));
        Assert.Equal(1, await shop.Services.DeliverOutboxAsync(DateTimeOffset.UtcNow.AddDays(2), Token));
        Assert.Equal(1, await shop.Services.DeliverOutboxAsync(DateTimeOffset.UtcNow.AddDays(2), Token));
        Assert.Equal((0, 0, 0, 1, 0), await Count(shop));
    }

    [Theory, OnBothServers]
    public async Task Delivery_on_demand_waits_for_a_running_worker(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var started = new TaskCompletionSource();
        var mail = shop.Script.Mail;
        shop.Script.Mail = async (e, db, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(700, ct);
            await mail(e, db, ct);
        };
        await shop.Start();
        await Add(shop, new OrderConfirmed("pen"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        Assert.Equal(0, await shop.Services.DeliverOutboxAsync(cancellationToken: Token));
        Assert.Equal(["mail pen", "print pen"], await shop.Notes());
    }

    [Fact]
    public async Task Canceled_delivery_on_demand_returns_the_message()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.RunWorker = false);
        using var stop = new CancellationTokenSource();
        shop.Script.Mail = async (_, _, ct) =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
        };
        await Add(shop, new OrderConfirmed("pen"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shop.Services.DeliverOutboxAsync(cancellationToken: stop.Token));
        var entry = Assert.Single(await shop.Outbox());
        Assert.Equal((0, null), (entry.Attempts, entry.LeaseId));
        Assert.Equal((1, 0, 0, 0, 0), await Count(shop));
    }

    [Fact]
    public async Task The_worker_reports_the_numbers_as_metrics()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.MaxAttempts = 1);
        await AddFor(shop, new OrderConfirmed("later"), DateTimeOffset.UtcNow.AddHours(1));
        var seen = new ConcurrentDictionary<string, double>();
        using var listener = new MeterListener
        {
            InstrumentPublished = static (instrument, l) =>
            {
                if (instrument.Meter.Name == "VeloMediator" && instrument.Name.StartsWith("velomediator.outbox.", StringComparison.Ordinal))
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        void Remember(string name, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var all = tags.ToArray().ToDictionary(static t => t.Key, static t => t.Value as string);
            Assert.Equal(nameof(ShopContext), all["velomediator.outbox.context"]);
            seen.AddOrUpdate(all.GetValueOrDefault("velomediator.outbox.state") ?? name, value, (_, old) => Math.Max(old, value)); // other tests report too
        }

        listener.SetMeasurementEventCallback<int>((i, value, tags, _) => Remember(i.Name, value, tags));
        listener.SetMeasurementEventCallback<double>((i, value, tags, _) => Remember(i.Name, value, tags));
        listener.Start();
        await shop.Start();
        await Shop.Until(() =>
        {
            listener.RecordObservableInstruments();
            return Task.FromResult(seen.GetValueOrDefault("scheduled") >= 1);
        });
        Assert.Equal(["given_up", "retrying", "running", "scheduled", "velomediator.outbox.oldest_waiting", "waiting"], seen.Keys.Order(StringComparer.Ordinal));
    }
}
