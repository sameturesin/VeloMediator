using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class OutboxTests(Databases databases)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<int> Add(Shop shop, params IOutboxMessage[] messages) => shop.Read(db =>
    {
        Array.ForEach(messages, m => db.AddToOutbox(m));
        return db.SaveChangesAsync(Token);
    });

    private static Task UntilDone(Shop shop) => Shop.Until(async () => (await shop.Outbox()) is { Length: > 0 } all && all.All(static e => e.DueAt is null));

    [Theory, OnBothServers]
    public async Task A_message_is_delivered_right_after_the_commit(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.PollingInterval = TimeSpan.FromHours(1)); // so only the signal can wake the worker
        await shop.Start();
        await Task.Delay(300, Token);
        shop.Script.Work = static (_, db, _, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderConfirmed("pen")));
            return Task.FromResult<Result<int>>(1);
        };
        await shop.Send(new Work("x"));
        await UntilDone(shop);
        Assert.Equal(["mail pen", "print pen"], await shop.Notes());
        var entry = Assert.Single(await shop.Outbox());
        Assert.Equal(("shop.order-confirmed.v1", 1, null, null), (entry.Name, entry.Attempts, entry.LeaseId, entry.LastError));
        Assert.NotNull(entry.DeliveredAt);
    }

    [Theory, OnBothServers]
    public async Task Only_the_handler_that_failed_runs_again(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var attempts = 0;
        shop.Script.Mail = async (e, db, ct) =>
        {
            db.Notes.Add(new Note { Text = "mail" });
            await db.SaveChangesAsync(ct);
            if (++attempts < 3)
            {
                throw new InvalidOperationException("secret");
            }
        };
        await Add(shop, new OrderConfirmed("s3cret"));
        await shop.Start();
        await UntilDone(shop);
        Assert.Equal(["mail", "print s3cret"], await shop.Notes()); // the first two notes were taken back
        Assert.Equal(3, Assert.Single(await shop.Outbox()).Attempts);
        Assert.All(shop.Logs.Entries, static l => Assert.DoesNotContain("s3cret", l, StringComparison.Ordinal));
    }

    [Theory, OnBothServers]
    public async Task A_message_that_always_fails_is_given_up_and_can_be_revived(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.MaxAttempts = 2);
        var broken = true;
        var mail = shop.Script.Mail;
        shop.Script.Mail = (e, db, ct) => broken ? throw new InvalidOperationException("secret") : mail(e, db, ct);
        await Add(shop, new OrderConfirmed("pen"));
        await shop.Start();
        await UntilDone(shop);
        var entry = Assert.Single(await shop.Outbox());
        Assert.NotNull(entry.GivenUpAt);
        Assert.Equal((2, null, "System.InvalidOperationException"), (entry.Attempts, entry.DeliveredAt, entry.LastError));

        // The worker logs after it has saved the state, so the entry can come a moment later.
        await Shop.Until(() => Task.FromResult(shop.Logs.Entries.Any(static l => l.StartsWith("Error", StringComparison.Ordinal) && l.Contains("was given up after 2 attempts", StringComparison.Ordinal))));

        broken = false;
        Assert.True(await shop.Read(db => db.RetryOutboxMessageAsync(entry.Id, Token)));
        Assert.False(await shop.Read(db => db.RetryOutboxMessageAsync(entry.Id, Token)));
        await Shop.Until(async () => Assert.Single(await shop.Outbox()).DeliveredAt is not null);
        Assert.Equal(["mail pen", "print pen"], await shop.Notes());
    }

    [Theory, OnBothServers]
    public async Task Two_workers_share_the_work_and_never_do_it_twice(Server server)
    {
        const int Count = 150;
        await using var first = await Shop.Create(databases, server, static o => o.Parallelism = 6);
        await using var second = Shop.Open(server, first.Connection, static o => o.Parallelism = 6);
        var byWorker = new ConcurrentDictionary<Shop, int>();
        var runs = new ConcurrentBag<string>();
        foreach (var shop in (Shop[])[first, second])
        {
            var mail = shop.Script.Mail;
            shop.Script.Mail = (e, db, ct) =>
            {
                byWorker.AddOrUpdate(shop, 1, static (_, n) => n + 1);
                runs.Add(e.Product);
                return mail(e, db, ct);
            };
        }

        await Add(first, [.. Enumerable.Range(0, Count).Select(static i => new OrderConfirmed($"{i}"))]);
        await Task.WhenAll(first.Start(), second.Start());
        await UntilDone(first);
        Assert.Equal(Count, runs.Count); // not even started twice
        Assert.Equal(Count, runs.Distinct().Count());
        Assert.Equal(2 * Count, (await first.Notes()).Distinct().Count());
        Assert.Equal(2, byWorker.Count);
        Assert.All(await first.Outbox(), static e => Assert.Equal(1, e.Attempts));
    }

    [Theory, OnBothServers]
    public async Task A_handler_ends_before_its_lease_does(Server server)
    {
        // The handler stops at 90 % of the lease. The rest, half a second here, is for saving the result, also on a busy machine.
        await using var shop = await Shop.Create(databases, server, static o => (o.Lease, o.MaxAttempts) = (TimeSpan.FromSeconds(5), 1));
        shop.Script.Mail = static (_, _, ct) => Task.Delay(Timeout.Infinite, ct);
        await Add(shop, new OrderConfirmed("pen"));
        await shop.Start();
        await UntilDone(shop);
        Assert.Equal("System.Threading.Tasks.TaskCanceledException", Assert.Single(await shop.Outbox()).LastError!.Split(',')[0]);
        Assert.DoesNotContain(shop.Logs.Entries, static l => l.Contains("longer than its lease", StringComparison.Ordinal));
    }

    [Theory, OnBothServers]
    public async Task A_handler_that_ignores_its_cancellation_still_changes_the_data_once(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => o.Lease = TimeSpan.FromSeconds(1));
        var mail = shop.Script.Mail;
        shop.Script.Mail = async (e, db, _) =>
        {
            await mail(e, db, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            await Task.Delay(2500, CancellationToken.None);
        };
        shop.Script.Print = static (_, _, _) => Task.CompletedTask;
        await Add(shop, new OrderConfirmed("pen"));
        await shop.Start();
        await Shop.Until(() => Task.FromResult(shop.Logs.Entries.Any(static l => l.Contains("longer than its lease", StringComparison.Ordinal))));

        // From now on the handler is quick, so that a repetition can succeed.
        shop.Script.Mail = mail;
        await UntilDone(shop);
        Assert.Equal(["mail pen"], await shop.Notes());
        Assert.True(Assert.Single(await shop.Outbox()).Attempts > 1);
    }

    [Fact]
    public async Task Names_that_nobody_knows_and_text_that_is_no_message_do_not_stop_the_others()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.MaxAttempts = 1);
        await Add(shop, new Unheard("s3cret"), new OrderConfirmed("s3cret"), new OrderConfirmed("good"));
        await shop.Read(static db => db.Outbox.Where(static e => e.Payload.Contains("s3cret") && e.Name.Contains("confirmed")).ExecuteUpdateAsync(static s => s.SetProperty(static e => e.Payload, "{\"Product\": s3cret"), Token));

        // The name of a class in the database is only text. It is never loaded.
        await Add(shop, new Unheard("other"));
        await shop.Read(static db => db.Outbox.Where(static e => e.Payload.Contains("other")).ExecuteUpdateAsync(static s => s.SetProperty(static e => e.Name, "System.Diagnostics.Process, System.Diagnostics.Process"), Token));
        await shop.Start();
        await UntilDone(shop);
        Assert.Equal(["mail good", "print good"], await shop.Notes());
        Assert.Equal(["System.Text.Json.JsonException", "Unknown message name", "Unknown message name"], (await shop.Outbox()).Select(static e => e.LastError).OfType<string>().Order());
        Assert.All(shop.Logs.Entries, static l => Assert.DoesNotContain("s3cret", l, StringComparison.Ordinal));
    }

    [Theory, OnBothServers]
    public async Task A_shutdown_lets_running_handlers_finish(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var started = new TaskCompletionSource();
        var mail = shop.Script.Mail;
        shop.Script.Mail = async (e, db, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(500, ct);
            await mail(e, db, ct);
        };
        await Add(shop, new OrderConfirmed("pen"));
        await shop.Start();
        await started.Task;
        await shop.Host.StopAsync(Token);
        await using var reader = Shop.Open(server, shop.Connection);
        Assert.NotNull(Assert.Single(await reader.Outbox()).DeliveredAt);
        Assert.Equal(["mail pen", "print pen"], await reader.Notes());
    }

    [Theory, OnBothServers]
    public async Task A_shutdown_without_patience_returns_the_message_at_once(Server server)
    {
        await using var shop = await Shop.Create(databases, server);
        var started = new TaskCompletionSource();
        shop.Script.Mail = async (_, _, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };
        await Add(shop, new OrderConfirmed("pen"));
        await shop.Start();
        await started.Task;
        using var impatient = new CancellationTokenSource(100);
        await Record.ExceptionAsync(() => shop.Host.StopAsync(impatient.Token));
        await using var next = Shop.Open(server, shop.Connection);
        await Shop.Until(async () => Assert.Single(await next.Outbox()).LeaseId is null);
        Assert.Equal(0, Assert.Single(await next.Outbox()).Attempts);
        await next.Start();
        await UntilDone(next);
        Assert.Equal(["mail pen", "print pen"], await next.Notes());
    }

    [Theory, OnBothServers]
    public async Task Old_entries_are_deleted_but_never_a_message_that_was_given_up(Server server)
    {
        await using var shop = await Shop.Create(databases, server, static o => (o.MaxAttempts, o.KeepDelivered, o.KeepResponses) = (1, TimeSpan.Zero, TimeSpan.Zero));
        shop.Script.Mail = static (e, _, _) => e.Product == "bad" ? throw new InvalidOperationException() : Task.CompletedTask;
        await shop.Send(new WorkOnce("key", "x"));
        await Add(shop, new OrderConfirmed("good"), new OrderConfirmed("bad"));
        await shop.Start();
        await UntilDone(shop);
        await shop.Host.StopAsync(Token);

        await using var next = Shop.Open(server, shop.Connection, static o => (o.KeepDelivered, o.KeepResponses) = (TimeSpan.Zero, TimeSpan.Zero));
        await next.Start(); // the worker cleans when it starts
        await Shop.Until(async () => (await next.Outbox()).Length == 1);
        Assert.NotNull(Assert.Single(await next.Outbox()).GivenUpAt);
        await Shop.Until(async () => await next.Read(static db => db.Set<InboxEntry>().CountAsync(Token)) == 1); // still needed, if the message is revived
        Assert.Equal(0, await next.Read(static db => db.Set<IdempotencyEntry>().CountAsync(Token)));
    }

    [Fact]
    public async Task The_trace_continues_in_the_handler()
    {
        using var listener = new ActivityListener { ShouldListenTo = static s => s.Name is "VeloMediator" or "test", Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource("test");
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        var seen = new TaskCompletionSource<ActivityTraceId>();
        shop.Script.Mail = (_, _, _) =>
        {
            seen.TrySetResult(Activity.Current!.TraceId);
            return Task.CompletedTask;
        };
        ActivityTraceId expected;
        using (var activity = source.StartActivity("request")!)
        {
            expected = activity.TraceId;
            await Add(shop, new OrderConfirmed("pen"));
        }

        await shop.Start();
        Assert.Equal(expected, await seen.Task.WaitAsync(TimeSpan.FromSeconds(20), Token));
    }

    [Fact]
    public async Task A_message_that_comes_from_a_handler_stays_in_the_same_trace()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener { ShouldListenTo = static s => s.Name is "VeloMediator" or "test", Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded, ActivityStopped = spans.Add };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource("test");
        await using var shop = await Shop.Create(databases, Server.PostgreSql, static o => o.MaxAttempts = 1);
        shop.Script.Mail = (e, db, _) =>
        {
            if (e.Product == "broken")
            {
                throw new InvalidOperationException("secret");
            }

            if (e.Product == "first")
            {
                // Saved by the unit of work, after the handler has returned.
                db.Orders.Add(new Order { Product = "second" }.Raise(new OrderConfirmed("broken")));
            }

            return Task.CompletedTask;
        };
        ActivityTraceId expected;
        using (var activity = source.StartActivity("request")!)
        {
            expected = activity.TraceId;
            await Add(shop, new OrderConfirmed("first"));
        }

        await shop.Start();
        await Shop.Until(async () => await shop.Outbox() is { Length: 2 } all && all.All(static e => e.DueAt is null));
        Assert.All(await shop.Outbox(), e => Assert.Equal(expected, ActivityContext.Parse(e.TraceParent!, null).TraceId));

        await Shop.Until(() => Task.FromResult(spans.Count(s => s.TraceId == expected && s.OperationName == "Deliver OrderConfirmed") == 4)); // two messages with two handlers each
        var handled = spans.Where(s => s.TraceId == expected && s.OperationName == "Handle OrderConfirmed").ToArray();
        Assert.Equal(4, handled.Length);
        Assert.All(handled, h => Assert.Single(spans, s => s.SpanId == h.ParentSpanId && s.OperationName == "Deliver OrderConfirmed"));
        var failed = Assert.Single(spans, s => s.TraceId == expected && s is { OperationName: "Deliver OrderConfirmed", Status: ActivityStatusCode.Error });
        Assert.Equal("System.InvalidOperationException", failed.GetTagItem("error.type"));
        Assert.Null(failed.StatusDescription);
    }

    [Fact]
    public async Task The_worker_survives_a_database_that_comes_later()
    {
        await using var shop = await Shop.Create(databases, Server.PostgreSql);
        await shop.Read(static db => db.Database.ExecuteSqlRawAsync("ALTER SCHEMA messaging RENAME TO away", Token));
        await shop.Start();
        await Shop.Until(() => Task.FromResult(shop.Logs.Entries.Any(static l => l.Contains("cannot be read", StringComparison.Ordinal))));
        await shop.Read(static db => db.Database.ExecuteSqlRawAsync("ALTER SCHEMA away RENAME TO messaging", Token));
        await Add(shop, new OrderConfirmed("pen"));
        await UntilDone(shop);
        Assert.Equal(2, (await shop.Notes()).Length);
    }

    [MessageName("shop.order-confirmed.v1")]
    private sealed record SameName : IOutboxMessage;

    private abstract record NoName : IOutboxMessage; // abstract, because the analyzer reports a concrete one

    [MessageName(" ")]
    private sealed record EmptyName : IOutboxMessage;

    private sealed class Catalog(params Type[] notifications) : INotificationCatalog
    {
        public IReadOnlyCollection<Type> Notifications => notifications;

        public IReadOnlyList<NotificationListener> ListenersOf(Type notification) => [];
    }

    [Theory]
    [InlineData(typeof(SameName), "have the same message name")]
    [InlineData(typeof(NoName), "needs a permanent name")]
    [InlineData(typeof(EmptyName), "1 to 200 characters")]
    public async Task A_wrong_name_stops_the_application_when_it_starts(Type message, string expected)
    {
        using var app = ShopApp.Create("PostgreSql", "Host=nowhere", configureServices: s => s.AddSingleton<INotificationCatalog>(new Catalog(typeof(OrderConfirmed), message)));
        Assert.Contains(expected, (await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pauses_grow_up_to_the_limit()
    {
        var options = new MediatorDatabaseOptions { RetryDelay = TimeSpan.FromSeconds(5), MaxRetryDelay = TimeSpan.FromMinutes(1) };
        foreach (var (attempt, seconds) in ((int, int)[])[(1, 5), (2, 10), (3, 20), (4, 40), (5, 60), (60, 60)])
        {
            Assert.InRange(options.PauseAfter(attempt).TotalSeconds, seconds, seconds * 1.25);
        }
    }
}
