using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors.Tests;

public sealed class AuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create() => new(static m => m.AddBehavior(typeof(AuditBehavior<,>)).AddBehavior(typeof(AuthorizationBehavior<,>)), static s => s.AddSingleton<TimeProvider>(new Clock()));

    private static void Allow(App app) => (app.Permissions.Granted["orders.write"], app.Permissions.Granted["orders.pay"]) = (PermissionResult.Granted, PermissionResult.Granted);

    [Fact]
    public async Task A_command_leaves_an_entry_without_its_content()
    {
        await using var app = Create();
        Allow(app);
        app.Script.Run = (call, _) =>
        {
            app.User.UserId = null; // the entry names the user who started the command
            return new(call);
        };
        using var activity = new Activity("test").Start();
        await app.Send(new Pay("secret"), Token);
        Assert.Equal(
            new AuditEntry("VeloMediator.Behaviors.Tests.Pay", "ada", "math", Clock.Now, TimeSpan.FromSeconds(1), AuditOutcome.Succeeded, null, activity.TraceId.ToHexString()),
            Assert.Single(app.Audit.Entries));
    }

    [Fact]
    public async Task Refused_failed_and_canceled_commands_leave_an_entry_too()
    {
        await using var app = Create();
        await app.Send(new Pay("x"), Token);
        await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new Plain("x"), Token));
        Allow(app);
        app.Script.Run = static (_, _) => throw new InvalidOperationException("secret");
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new Pay("x"), Token));
        app.Script.Run = static (_, ct) => throw new OperationCanceledException(ct);
        await Assert.ThrowsAsync<OperationCanceledException>(() => app.Send(new Pay("x"), new CancellationToken(true)));
        Assert.Equal(
            [(AuditOutcome.Failed, "forbidden"), (AuditOutcome.Failed, "forbidden"), (AuditOutcome.Failed, "System.InvalidOperationException"), (AuditOutcome.Canceled, null)],
            app.Audit.Entries.Select(static e => (e.Outcome, e.Reason)));
    }

    [Fact]
    public async Task Queries_are_not_audited()
    {
        await using var app = Create();
        await app.Send(new GetPrice("x"), Token);
        Assert.Empty(app.Audit.Entries);
    }

    [Fact]
    public async Task A_lost_entry_is_logged_and_does_not_change_the_result()
    {
        await using var app = Create();
        Allow(app);
        app.Audit.Fails = true;
        Assert.Equal(1, (await app.Send(new Pay("secret"), Token)).Value);
        var (level, text, exception) = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("UserId = ada", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
    }

    /// <summary>Every look at the stopwatch is one second later.</summary>
    private sealed class Clock : TimeProvider
    {
        private long _ticks;

        public static DateTimeOffset Now { get; } = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        public override long TimestampFrequency => 1;

        public override DateTimeOffset GetUtcNow() => Now;

        public override long GetTimestamp() => Interlocked.Increment(ref _ticks);
    }
}
