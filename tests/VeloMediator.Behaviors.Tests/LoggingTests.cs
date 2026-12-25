using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors.Tests;

public sealed class LoggingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(Action<RequestLoggingOptions>? configure = null)
        => new(static m => m.AddBehavior(typeof(LoggingBehavior<,>)), s => s.Configure(configure ?? (static _ => { })));

    [Fact]
    public async Task A_success_is_logged_with_its_name_only()
    {
        await using var app = Create();
        await app.Send(new Pay("Ada Lovelace"), Token);
        var (level, text, _) = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Matches(@"^Pay succeeded in \d+\.\d ms$", text);
    }

    [Fact]
    public async Task A_slow_request_is_a_warning()
    {
        await using var app = Create(static o => o.SlowThreshold = TimeSpan.Zero);
        await app.Send(new Pay("x"), Token);
        var (level, text, _) = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.StartsWith("Pay succeeded, but was slow", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FailureKind.NotFound, LogLevel.Information)]
    [InlineData(FailureKind.Validation, LogLevel.Information)]
    [InlineData(FailureKind.Unavailable, LogLevel.Warning)]
    [InlineData(FailureKind.Unexpected, LogLevel.Warning)]
    public async Task A_failure_is_logged_with_its_code_but_not_its_text(FailureKind kind, LogLevel expected)
    {
        await using var app = Create();
        app.Script.Run = (_, _) => new(new Failure(kind, "the.code", "Ada is unknown"));
        await app.Send(new Pay("Ada"), Token);
        await Assert.ThrowsAsync<RequestFailedException>(() => FailWithoutResult(app, kind));
        Assert.Equal(2, app.Logs.Entries.Count);
        Assert.All(app.Logs.Entries, e =>
        {
            Assert.Equal(expected, e.Level);
            Assert.Contains($"failed with {kind} (the.code)", e.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ada", e.Text, StringComparison.Ordinal);
            Assert.Null(e.Exception);
        });
    }

    private static Task<int> FailWithoutResult(App app, FailureKind kind)
    {
        app.Script.Run = (_, _) => throw new RequestFailedException(new Failure(kind, "the.code", "Ada is unknown"));
        return app.Send(new Plain("Ada"), Token);
    }

    [Fact]
    public async Task An_exception_is_logged_as_an_error_without_its_text()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => throw new InvalidOperationException("Ada");
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new Pay("x"), Token));
        var (level, text, exception) = Assert.Single(app.Logs.Entries);
        Assert.Equal((LogLevel.Error, null), (level, exception));
        Assert.StartsWith("Pay threw System.InvalidOperationException after", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_cancellation_by_the_caller_is_not_an_error()
    {
        await using var app = Create();
        app.Script.Run = static (_, ct) => throw new OperationCanceledException(ct);
        await Assert.ThrowsAsync<OperationCanceledException>(() => app.Send(new Pay("x"), new CancellationToken(true)));
        await Assert.ThrowsAsync<OperationCanceledException>(() => app.Send(new Pay("x"), Token));
        Assert.Equal([LogLevel.Information, LogLevel.Error], app.Logs.Entries.Select(static e => e.Level));
    }
}
