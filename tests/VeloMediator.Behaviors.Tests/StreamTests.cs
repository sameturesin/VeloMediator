using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors.Tests;

public sealed class StreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Logged(Action<RequestLoggingOptions>? configure = null) => new(static m => m.AddBehavior(typeof(StreamLoggingBehavior<,>)), s => s.Configure(configure ?? (static _ => { })));

    private static App Limited(Action<RequestResilienceOptions>? configure = null) => new(static m => m.AddBehavior(typeof(StreamTimeoutBehavior<,>)), s => s.Configure(configure ?? (static _ => { })));

    private static async Task<List<int>> Read(App app, IStreamQuery<int> query, int take = int.MaxValue, Func<Task>? work = null, CancellationToken? token = null)
    {
        await using var scope = app.Services.CreateAsyncScope();
        List<int> items = [];
        await foreach (var item in scope.ServiceProvider.GetRequiredService<ISender>().Stream(query, token ?? Token))
        {
            items.Add(item);
            if (work is not null)
            {
                await work();
            }

            if (items.Count == take)
            {
                break;
            }
        }

        return items;
    }

    private static async IAsyncEnumerable<int> Then(Func<CancellationToken, Task> last, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return 1;
        yield return 2;
        await last(cancellationToken);
        yield return 3;
    }

    [Fact]
    public async Task A_whole_stream_is_logged_once_with_the_number_of_its_items()
    {
        await using var app = Logged();
        Assert.Equal([1, 2, 3], await Read(app, new Feed()));
        var (level, text, _) = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Matches(@"^Feed returned 3 items in \d+\.\d ms$", text);
    }

    [Fact]
    public async Task Only_the_time_of_the_handler_makes_a_stream_slow()
    {
        await using var app = Logged(static o => o.SlowThreshold = TimeSpan.FromMilliseconds(300));
        await Read(app, new Feed(), work: static () => Task.Delay(150, Token));
        app.Script.Feed = static ct => Then(static c => Task.Delay(400, c), ct);
        await Read(app, new Feed());
        Assert.Equal([LogLevel.Information, LogLevel.Warning], app.Logs.Entries.Select(static e => e.Level));
    }

    [Fact]
    public async Task A_caller_that_stops_early_or_cancels_is_no_error()
    {
        await using var app = Logged();
        await Read(app, new Feed(), take: 2);
        using var source = new CancellationTokenSource();
        app.Script.Feed = ct => Then(
            c =>
            {
                source.Cancel();
                c.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
            ct);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Read(app, new Feed(), token: source.Token));
        Assert.All(app.Logs.Entries, static e =>
        {
            Assert.Equal(LogLevel.Information, e.Level);
            Assert.StartsWith("Feed was stopped by the caller after 2 items", e.Text, StringComparison.Ordinal);
        });
        Assert.Equal(2, app.Logs.Entries.Count);
    }

    [Fact]
    public async Task Errors_are_logged_without_their_text()
    {
        await using var app = Logged();
        app.Script.Feed = static ct => Then(static _ => throw new InvalidOperationException("secret"), ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Read(app, new Feed()));
        app.Script.Feed = static ct => Then(static _ => throw new RequestFailedException(new Failure(FailureKind.NotFound, "the.code", "secret")), ct);
        await Assert.ThrowsAsync<RequestFailedException>(() => Read(app, new Feed()));
        app.Script.Feed = static _ => throw new InvalidOperationException("secret"); // before the stream exists
        await Assert.ThrowsAsync<InvalidOperationException>(() => Read(app, new Feed()));
        Assert.Equal([LogLevel.Error, LogLevel.Information, LogLevel.Error], app.Logs.Entries.Select(static e => e.Level));
        Assert.Contains("threw System.InvalidOperationException after 2 items", app.Logs.Entries.First().Text, StringComparison.Ordinal);
        Assert.Contains("failed with NotFound (the.code) after 2 items", app.Logs.Entries.ElementAt(1).Text, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Logs.Entries, static e => e.Text.Contains("secret", StringComparison.Ordinal) || e.Exception is not null);
    }

    [Fact]
    public async Task A_stream_that_stops_is_canceled_and_fails()
    {
        await using var app = Limited();
        var canceled = false;
        app.Script.Feed = ct => Then(
            async c =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, c);
                }
                finally
                {
                    canceled = c.IsCancellationRequested;
                }
            },
            ct);
        var exception = await Assert.ThrowsAsync<RequestFailedException>(() => Read(app, new Feed()));
        Assert.Equal((FailureKind.Unavailable, "timeout", true), (exception.Failure.Kind, exception.Failure.Code, canceled));
    }

    [Fact]
    public async Task The_caller_may_take_longer_than_the_limit()
    {
        await using var app = Limited();
        Assert.Equal([1, 2, 3], await Read(app, new Feed(), work: static () => Task.Delay(400, Token)));
    }

    [Fact]
    public async Task The_options_hold_for_queries_without_the_attribute()
    {
        await using var app = Limited(static o => o.StreamTimeout = TimeSpan.FromMilliseconds(100));
        app.Script.Feed = static ct => Then(static c => Task.Delay(Timeout.Infinite, c), ct);
        await Assert.ThrowsAsync<RequestFailedException>(() => Read(app, new PlainFeed()));
        await using var unlimited = Limited(static o => o.StreamTimeout = Timeout.InfiniteTimeSpan);
        unlimited.Script.Feed = static ct => Then(static c => Task.Delay(300, c), ct);
        Assert.Equal([1, 2, 3], await Read(unlimited, new PlainFeed()));
    }

    [Fact]
    public async Task A_cancellation_by_the_caller_stays_one()
    {
        await using var app = Limited();
        using var source = new CancellationTokenSource(50);
        app.Script.Feed = static ct => Then(static c => Task.Delay(Timeout.Infinite, c), ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read(app, new Feed(), token: source.Token));
    }

    [Fact]
    public async Task Retries_of_a_stream_are_refused()
    {
        await using var app = Limited();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Read(app, new RepeatedFeed()));
    }
}
