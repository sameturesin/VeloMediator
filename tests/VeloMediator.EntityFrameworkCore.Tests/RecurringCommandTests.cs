using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.EntityFrameworkCore.TestApp;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class RecurringCommandTests(Databases databases)
{
    private const string Name = "shop.clean-up";
    private const string Yearly = "0 0 1 1 *";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Shop Open(Server server, string connection, Action<RecurringCommandOptions>? configure = null, string schedule = Yearly, Func<DateTimeOffset, ICommand<Result<int>>>? create = null, Action<MediatorDatabaseOptions>? database = null)
        => Shop.Open(server, connection, database, services: s => s.AddRecurringCommand(Name, schedule, create ?? (static _ => new Work("x")), o =>
        {
            o.RetryDelay = TimeSpan.Zero;
            configure?.Invoke(o);
        }));

    private static Task<RecurringCommandEntry?> Entry(Shop shop) => shop.Read(static db => db.Set<RecurringCommandEntry>().AsNoTracking().SingleOrDefaultAsync(Token));

    /// <summary>A server that has written its schedule and stopped. Then the time of the next run is moved.</summary>
    private static async Task Plan(Server server, string connection, TimeSpan ago, string schedule = Yearly)
    {
        await using var shop = Open(server, connection, schedule: schedule);
        await shop.Start();
        await Shop.Until(async () => await Entry(shop) is not null);
        var due = DateTimeOffset.UtcNow - ago;
        await shop.Read(db => db.Set<RecurringCommandEntry>().ExecuteUpdateAsync(s => s.SetProperty(static e => e.DueAt, due).SetProperty(static e => e.PlannedFor, due), Token));
        Assert.Equal(0, shop.Script.Calls);
    }

    [Theory, OnBothServers]
    public async Task A_run_that_was_missed_happens_once_on_one_of_the_servers(Server server)
    {
        var connection = await databases.Create(server);
        await Plan(server, connection, TimeSpan.FromDays(3));
        List<DateTimeOffset> planned = [];
        await using var first = Open(server, connection, create: at =>
        {
            planned.Add(at);
            return new Work("x");
        });
        await using var second = Open(server, connection);
        await Task.WhenAll(first.Start(), second.Start());
        await Shop.Until(async () => (await Entry(first))!.SucceededAt is not null);
        await Task.Delay(300, Token);
        Assert.Equal(1, first.Script.Calls + second.Script.Calls);
        Assert.Equal(1, await first.Orders());
        var entry = (await Entry(first))!;
        var next = new DateTimeOffset(DateTimeOffset.UtcNow.Year + 1, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal((next, next, null, 0, null), (entry.PlannedFor, entry.DueAt, entry.LeaseId, entry.Attempts, entry.LastError));
        Assert.Contains(first.Logs.Entries.Concat(second.Logs.Entries), static l => l.StartsWith("Information Recurring command shop.clean-up", StringComparison.Ordinal) && l.EndsWith("succeeded", StringComparison.Ordinal));
        Assert.All(planned.Skip(1), static p => Assert.True(DateTimeOffset.UtcNow - p > TimeSpan.FromDays(2))); // the first one only shows the type
    }

    [Theory, OnBothServers]
    public async Task A_failed_run_is_taken_back_repeated_and_at_last_given_up(Server server)
    {
        var connection = await databases.Create(server);
        await Plan(server, connection, TimeSpan.Zero);
        await using var shop = Open(server, connection);
        shop.Script.Work = static async (call, db, _, ct) =>
        {
            db.Orders.Add(new Order { Product = "pen" });
            await db.SaveChangesAsync(ct);
            return call == 1 ? throw new InvalidOperationException("secret") : new Failure(FailureKind.Conflict, "shop.closed", "secret");
        };
        await shop.Start();
        await Shop.Until(async () => (await Entry(shop))!.PlannedFor > DateTimeOffset.UtcNow);
        Assert.Equal((3, 0), (shop.Script.Calls, await shop.Orders()));
        var entry = (await Entry(shop))!;
        Assert.Equal(("shop.closed", 0, null, null), (entry.LastError, entry.Attempts, entry.LeaseId, entry.SucceededAt));
        Assert.NotNull(entry.FailedAt);
        Assert.Equal(["Warning", "Warning", "Warning", "Error"], shop.Logs.Entries.Select(static l => l.Split(' ')[0]));
        Assert.DoesNotContain(shop.Logs.Entries, static l => l.Contains("secret", StringComparison.Ordinal));

        // An operator repairs the reason and starts it by hand. The schedule stays.
        shop.Script.Work = static (_, db, _, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" });
            return Task.FromResult<Result<int>>(1);
        };
        Assert.True(await shop.Read(static db => db.RunRecurringCommandNowAsync(Name, Token)));
        Assert.False(await shop.Read(static db => db.RunRecurringCommandNowAsync("shop.other", Token)));
        await Shop.Until(async () => (await Entry(shop))!.SucceededAt is not null);
        Assert.Equal((1, entry.PlannedFor, null), (await shop.Orders(), (await Entry(shop))!.PlannedFor, (await Entry(shop))!.LastError));
    }

    [Theory, OnBothServers]
    public async Task A_long_run_keeps_its_lease(Server server)
    {
        var connection = await databases.Create(server);
        await Plan(server, connection, TimeSpan.Zero);
        await using var first = Open(server, connection, static o => o.Lease = TimeSpan.FromSeconds(2));
        await using var second = Open(server, connection, static o => o.Lease = TimeSpan.FromSeconds(2));
        first.Script.Work = second.Script.Work = static async (_, _, _, ct) =>
        {
            await Task.Delay(5000, ct);
            return 1;
        };
        await Task.WhenAll(first.Start(), second.Start());
        await Shop.Until(async () => (await Entry(first))!.SucceededAt is not null);
        Assert.Equal(1, first.Script.Calls + second.Script.Calls);
    }

    [Theory, OnBothServers]
    public async Task A_server_that_has_lost_its_lease_cannot_commit(Server server)
    {
        var connection = await databases.Create(server);
        await Plan(server, connection, TimeSpan.Zero);
        await using var shop = Open(server, connection);
        shop.Script.Work = async (_, db, _, _) =>
        {
            db.Orders.Add(new Order { Product = "pen" });

            // Another server believes that this one is dead.
            await shop.Read(static other => other.Set<RecurringCommandEntry>().ExecuteUpdateAsync(static s => s.SetProperty(static e => e.LeaseId, Guid.NewGuid()), Token));
            return 1;
        };
        await shop.Start();
        await Shop.Until(() => Task.FromResult(shop.Logs.Entries.Any(static l => l.Contains("lost its lease. Another", StringComparison.Ordinal))));
        Assert.Equal((1, 0), (shop.Script.Calls, await shop.Orders()));
    }

    [Theory, OnBothServers]
    public async Task Another_schedule_replaces_the_old_one(Server server)
    {
        var connection = await databases.Create(server);
        await Plan(server, connection, TimeSpan.FromDays(1));
        await using var shop = Open(server, connection, schedule: "0 0 1 2 *");
        await shop.Start();
        await Shop.Until(async () => (await Entry(shop))!.Schedule == "0 0 1 2 * (UTC)");
        await Task.Delay(300, Token);
        Assert.Equal((0, 2), (shop.Script.Calls, (await Entry(shop))!.DueAt.Month)); // the old time is not made up for
    }

    [Fact]
    public async Task A_run_that_is_too_late_is_left_out()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await Plan(Server.PostgreSql, connection, TimeSpan.FromHours(2));
        await using var shop = Open(Server.PostgreSql, connection, static o => o.SkipAfter = TimeSpan.FromHours(1));
        await shop.Start();
        await Shop.Until(async () => (await Entry(shop))!.PlannedFor > DateTimeOffset.UtcNow);
        Assert.Equal(0, shop.Script.Calls);
        Assert.Contains("was left out", Assert.Single(shop.Logs.Entries), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_that_kills_the_process_again_and_again_is_given_up()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await Plan(Server.PostgreSql, connection, TimeSpan.Zero);
        await using var shop = Open(Server.PostgreSql, connection);
        await shop.Read(static db => db.Set<RecurringCommandEntry>().ExecuteUpdateAsync(static s => s.SetProperty(static e => e.Attempts, 3).SetProperty(static e => e.LeaseId, Guid.NewGuid()), Token));
        await shop.Start();
        await Shop.Until(async () => (await Entry(shop))!.LastError == "crash");
        Assert.Equal((0, 0), (shop.Script.Calls, (await Entry(shop))!.Attempts));
    }

    [Fact]
    public async Task The_time_limit_cancels_a_run()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await Plan(Server.PostgreSql, connection, TimeSpan.Zero);
        await using var shop = Open(Server.PostgreSql, connection, static o => (o.TimeLimit, o.MaxAttempts) = (TimeSpan.FromMilliseconds(500), 1));
        shop.Script.Work = static async (_, _, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 1;
        };
        await shop.Start();
        await Shop.Until(async () => (await Entry(shop))!.LastError == "timeout");
    }

    [Fact]
    public async Task A_shutdown_gives_the_run_back()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await Plan(Server.PostgreSql, connection, TimeSpan.Zero);
        var shop = Open(Server.PostgreSql, connection);
        var started = new TaskCompletionSource();
        shop.Script.Work = async (_, _, _, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return 1;
        };
        await shop.Start();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        using (var now = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
        {
            await shop.Host.StopAsync(now.Token);
        }

        var entry = await shop.Read(static db => db.Set<RecurringCommandEntry>().AsNoTracking().SingleAsync(Token));
        Assert.Equal((null, 0, null), (entry.LeaseId, entry.Attempts, entry.LastError));
        Assert.True(entry.DueAt <= DateTimeOffset.UtcNow.AddSeconds(1));
        shop.Host.Dispose();
    }

    [Fact]
    public async Task The_command_has_the_chosen_user_the_zone_and_a_trace_of_its_own()
    {
        var connection = await databases.Create(Server.PostgreSql);
        DateTimeOffset planned = default;
        (string? User, string? Group) seen = default;
        using var listener = new ActivityListener { ShouldListenTo = static s => s.Name == "VeloMediator", Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded };
        var traces = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        listener.ActivityStopped = traces.Enqueue;
        ActivitySource.AddActivityListener(listener);
        await using var shop = Open(
            Server.PostgreSql,
            connection,
            static o => (o.UserId, o.GroupId, o.TimeZone) = ("system", "math", TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")),
            create: at =>
            {
                planned = at;
                return new Work("x");
            });
        shop.Script.Work = (_, _, services, _) =>
        {
            var user = services.GetRequiredService<VeloMediator.Behaviors.IRequestUser>();
            seen = (user.UserId, user.GroupId);
            return Task.FromResult<Result<int>>(1);
        };
        using var outer = new Activity("start").Start();
        await shop.Start();
        await Shop.Until(async () => await Entry(shop) is not null);
        Assert.Equal(15, (await Entry(shop))!.DueAt.Hour); // midnight in Tokyo
        Assert.True(await shop.Read(static db => db.RunRecurringCommandNowAsync(Name, Token)));
        await Shop.Until(async () => (await Entry(shop))!.SucceededAt is not null);
        Assert.Equal((("system", "math"), TimeSpan.FromHours(9)), (seen, planned.Offset));
        await Shop.Until(() => Task.FromResult(traces.Any(static a => Name.Equals(a.GetTagItem("velomediator.recurring.name")))));
        var trace = Assert.Single(traces, static a => Name.Equals(a.GetTagItem("velomediator.recurring.name")));
        Assert.Equal("Run Work", trace.DisplayName);
        Assert.NotEqual(outer.TraceId, trace.TraceId);
    }

    [Fact]
    public async Task The_worker_survives_a_database_that_is_away_for_a_moment()
    {
        var connection = await databases.Create(Server.PostgreSql);
        await Plan(Server.PostgreSql, connection, TimeSpan.FromMinutes(1));
        await using var shop = Open(Server.PostgreSql, connection);
        await shop.Read(static db => db.Database.ExecuteSqlRawAsync("ALTER SCHEMA messaging RENAME TO away", Token));
        await shop.Start();
        await Shop.Until(() => Task.FromResult(shop.Logs.Entries.Length > 0));
        Assert.Equal(0, shop.Script.Calls);
        await shop.Read(static db => db.Database.ExecuteSqlRawAsync("ALTER SCHEMA away RENAME TO messaging", Token));
        await Shop.Until(async () => (await Entry(shop))!.SucceededAt is not null);
        Assert.Equal(1, shop.Script.Calls);
    }

    [Fact]
    public async Task A_program_without_a_worker_runs_nothing()
    {
        await using var shop = Open(Server.PostgreSql, await databases.Create(Server.PostgreSql), database: static o => o.RunWorker = false);
        await shop.Start();
        await Task.Delay(300, Token);
        Assert.Null(await Entry(shop));
    }

    [Fact]
    public void Mistakes_in_the_setup_are_found_at_the_start()
    {
        var services = new ServiceCollection().AddRecurringCommand("a", "@daily", static _ => new Work("x"));
        Assert.Throws<ArgumentException>(() => services.AddRecurringCommand("a", "@daily", static _ => new Work("x")));
        Assert.Throws<ArgumentException>(() => services.AddRecurringCommand("b", "every day", static _ => new Work("x")));
        Assert.Throws<ArgumentException>(() => services.AddRecurringCommand(" ", "@daily", static _ => new Work("x")));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddRecurringCommand("b", "@daily", static _ => new Work("x"), static o => o.MaxAttempts = 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddRecurringCommand("b", "@daily", static _ => new Work("x"), static o => o.TimeLimit = TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddRecurringCommand("b", "@daily", static _ => new Work("x"), static o => o.SkipAfter = TimeSpan.Zero));
    }
}
