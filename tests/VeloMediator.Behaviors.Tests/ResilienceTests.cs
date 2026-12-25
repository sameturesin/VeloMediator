using System.Data.Common;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;

namespace VeloMediator.Behaviors.Tests;

public sealed class ResilienceTests
{
    private static readonly Failure Busy = new(FailureKind.Unavailable, "busy", "Busy.");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(Action<RequestResilienceOptions>? configure = null) => new(static m => m.AddBehavior(typeof(ResilienceBehavior<,>)), s => s
        .Configure<RequestResilienceOptions>(o =>
        {
            o.Delay = TimeSpan.FromMilliseconds(1);
            configure?.Invoke(o);
        })
        .AddResiliencePipeline("mine", static b => b.AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 4, Delay = TimeSpan.Zero })));

    [Fact]
    public async Task A_query_is_tried_three_times()
    {
        await using var app = Create();
        app.Script.Run = static (call, _) => call < 3 ? throw new TimeoutException("secret") : new(call);
        Assert.Equal(3, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Equal(["GetPrice failed with System.TimeoutException. Retry 1 follows.", "GetPrice failed with System.TimeoutException. Retry 2 follows."], app.Logs.Entries.Select(static e => e.Text));
    }

    [Fact]
    public async Task A_command_is_tried_once_unless_it_says_otherwise()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => throw new TimeoutException();
        await Assert.ThrowsAsync<TimeoutException>(() => app.Send(new Pay("a"), Token));
        Assert.Equal(1, app.Script.Calls);
        await Assert.ThrowsAsync<TimeoutException>(() => app.Send(new RepeatableCommand("a"), Token));
        Assert.Equal(3, app.Script.Calls);
    }

    [Fact]
    public async Task A_failure_that_may_pass_is_tried_again_and_others_are_not()
    {
        await using var app = Create();
        app.Script.Run = static (call, _) => call == 1 ? new(Busy) : new(call);
        Assert.Equal(2, (await app.Send(new GetPrice("a"), Token)).Value);
        app.Script.Run = static (_, _) => new(new Failure(FailureKind.NotFound, "none", "None."));
        Assert.Equal("none", (await app.Send(new GetPrice("a"), Token)).Failure!.Code);
        Assert.Equal(3, app.Script.Calls);
        app.Script.Run = static (_, _) => throw new RequestFailedException(Busy);
        await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new GetOurs("a"), Token));
        Assert.Equal(6, app.Script.Calls);
    }

    public static TheoryData<Exception, bool> Exceptions => new()
    {
        { new InvalidOperationException(), false },
        { new InvalidOperationException("EF", new DatabaseException(true)), true },
        { new DatabaseException(false), false },
        { new HttpRequestException(), true },
        { new HttpRequestException(null, null, HttpStatusCode.ServiceUnavailable), true },
        { new HttpRequestException(null, null, HttpStatusCode.BadRequest), false },
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task Only_errors_that_may_pass_are_tried_again(Exception exception, bool again)
    {
        await using var app = Create();
        app.Script.Run = (_, _) => throw exception;
        await Assert.ThrowsAsync(exception.GetType(), () => app.Send(new GetPrice("a"), Token));
        Assert.Equal(again ? 3 : 1, app.Script.Calls);
    }

    [Fact]
    public async Task A_request_that_takes_too_long_fails_as_unavailable()
    {
        await using var app = Create();
        app.Script.Run = static async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        };
        var failure = (await app.Send(new QuickQuery("a"), Token).WaitAsync(TimeSpan.FromSeconds(10), Token)).Failure!;
        Assert.Equal((FailureKind.Unavailable, "timeout"), (failure.Kind, failure.Code));
    }

    [Fact]
    public async Task The_limit_can_be_turned_off_and_the_caller_can_still_cancel()
    {
        await using var app = Create(static o => (o.Timeout, o.QueryRetries) = (Timeout.InfiniteTimeSpan, 0));
        app.Script.Run = static async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        };
        using var source = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Send(new GetPrice("a"), source.Token));
    }

    [Fact]
    public async Task A_pipeline_of_the_application_can_take_over()
    {
        await using var app = Create();
        app.Script.Run = static (call, _) => call < 5 ? throw new InvalidOperationException() : new(call);
        Assert.Equal(5, (await app.Send(new NamedPipeline("a"), Token)).Value);
    }

    public sealed class DatabaseException(bool isTransient) : DbException
    {
        public override bool IsTransient => isTransient;
    }
}
