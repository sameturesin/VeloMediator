using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace VeloMediator.Behaviors.Tests;

public sealed class CircuitBreakerTests
{
    private static readonly Failure Busy = new(FailureKind.Unavailable, "busy", "Busy.");

    private static readonly TimeSpan Break = TimeSpan.FromMilliseconds(500);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(Action<RequestCircuitBreakerOptions>? configure = null, bool alone = false) => new(
        m =>
        {
            m.AddBehavior(typeof(CircuitBreakerBehavior<,>));
            if (!alone)
            {
                m.AddBehavior(typeof(ResilienceBehavior<,>)); // turns the exception of a time limit into a failure
            }
        },
        s => s.Configure<RequestResilienceOptions>(static o => o.Delay = TimeSpan.Zero).Configure<RequestCircuitBreakerOptions>(o =>
        {
            (o.MinimumThroughput, o.BreakDuration) = (2, Break);
            configure?.Invoke(o);
        }));

    private static Task AfterTheBreak() => Task.Delay(Break + TimeSpan.FromMilliseconds(150), Token);

    private static async Task Open(App app)
    {
        app.Script.Run = static (_, _) => new(Busy);
        await app.Send(new Charge("a"), Token);
        await app.Send(new Charge("a"), Token);
        Assert.Equal("circuit.open", await CodeOf(app));
    }

    private static async Task<string?> CodeOf(App app) => (await app.Send(new Charge("a"), Token)).Failure?.Code;

    [Fact]
    public async Task A_broken_service_is_left_alone_until_a_test_request_succeeds()
    {
        await using var app = Create();
        await Open(app);
        var failure = (await app.Send(new Charge("a"), Token)).Failure!;
        Assert.Equal((FailureKind.Unavailable, "circuit.open"), (failure.Kind, failure.Code));
        Assert.Equal(2, app.Script.Calls);

        await AfterTheBreak();
        Assert.Equal("busy", await CodeOf(app)); // the test request
        Assert.Equal("circuit.open", await CodeOf(app));
        Assert.Equal(3, app.Script.Calls);

        await AfterTheBreak();
        app.Script.Run = static (call, _) => new(call);
        Assert.Null(await CodeOf(app));
        Assert.Null(await CodeOf(app));
        Assert.Equal(5, app.Script.Calls);
        Assert.Equal(
            [
                (LogLevel.Error, "The circuit bank is open for 0.5 seconds. The last request failed with busy."),
                (LogLevel.Error, "The circuit bank is open for 0.5 seconds. The last request failed with busy."),
                (LogLevel.Information, "The circuit bank is closed again."),
            ],
            app.Logs.Entries.Select(static e => (e.Level, e.Text)));
    }

    [Fact]
    public async Task Requests_with_the_same_name_share_a_circuit_and_others_do_not()
    {
        await using var app = Create();
        await Open(app);
        Assert.Equal("circuit.open", (await app.Send(new GetBalance("a"), Token)).Failure!.Code);
        app.Script.Run = static (call, _) => new(call);
        Assert.Equal(3, await app.Send(new SendMail("a"), Token));
        Assert.Equal(4, (await app.Send(new Uncached("a"), Token)).Value);
    }

    [Fact]
    public async Task Without_a_place_for_a_failure_it_is_thrown()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => throw new TimeoutException();
        await Assert.ThrowsAsync<TimeoutException>(() => app.Send(new SendMail("a"), Token));
        await Assert.ThrowsAsync<TimeoutException>(() => app.Send(new SendMail("a"), Token));
        Assert.Equal("circuit.open", (await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new SendMail("a"), Token))).Failure.Code);
    }

    [Fact]
    public async Task A_request_counts_once_with_all_its_retries_and_a_timeout_counts()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => throw new TimeoutException();
        await Assert.ThrowsAsync<TimeoutException>(() => app.Send(new GetBalance("a"), Token));
        Assert.Equal(2, app.Script.Calls);
        app.Script.Run = static async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        };
        Assert.Equal("timeout", (await app.Send(new GetBalance("a"), Token)).Failure!.Code);
        Assert.Equal("circuit.open", (await app.Send(new GetBalance("a"), Token)).Failure!.Code);
        Assert.Equal(3, app.Script.Calls);
    }

    public static TheoryData<Exception, bool> Exceptions => new()
    {
        { new InvalidOperationException(), false },
        { new OperationCanceledException(), false },
        { new HttpRequestException(), true },
        { new RequestFailedException(Busy), true },
        { new RequestFailedException(new Failure(FailureKind.NotFound, "none", "None.")), false },
        { new TimeoutRejectedException(), true }, // from a pipeline of an HttpClient
        { new BrokenCircuitException(), true },
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task Only_errors_of_the_service_count(Exception exception, bool counts)
    {
        await using var app = Create(alone: true);
        app.Script.Run = (_, _) => throw exception;
        for (var i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync(exception.GetType(), () => app.Send(new Charge("a"), Token));
        }

        app.Script.Run = static (call, _) => new(call);
        Assert.Equal(counts ? "circuit.open" : null, await CodeOf(app));
    }

    [Fact]
    public async Task A_failure_that_is_the_fault_of_the_caller_does_not_count()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => new(new Failure(FailureKind.Conflict, "taken", "Taken."));
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("taken", await CodeOf(app));
        }
    }

    [Fact]
    public async Task A_canceled_test_request_does_not_close_the_circuit()
    {
        await using var app = Create();
        await Open(app);
        await AfterTheBreak();
        app.Script.Run = static async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        };
        using var source = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Send(new Charge("a"), source.Token));
        Assert.Equal("circuit.open", await CodeOf(app));
    }

    [Fact]
    public async Task A_test_request_may_send_another_request_of_the_same_circuit()
    {
        await using var app = Create();
        await Open(app);
        await AfterTheBreak();
        app.Script.Run = async (call, ct) => call == 3 ? await app.Send(new GetBalance("a"), ct) : call;
        Assert.Equal(4, (await app.Send(new Charge("a"), Token)).Value);
        Assert.Equal(5, (await app.Send(new Charge("a"), Token)).Value);
    }

    [Fact]
    public async Task One_circuit_can_have_its_own_settings()
    {
        await using var app = Create(static o =>
        {
            o.For("bank", static b => b.MinimumThroughput = 100);
            o.For("bank", static b => b.MinimumThroughput -= 96);
            o.ShouldCount = static e => e is InvalidOperationException; // later, and still taken over
        });
        app.Script.Run = static (_, _) => throw new InvalidOperationException();
        for (var i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new SendMail("a"), Token));
        }

        await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new SendMail("a"), Token));
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new Charge("a"), Token));
        }

        Assert.Equal("circuit.open", await CodeOf(app));
    }

    [Fact]
    public async Task Each_service_provider_has_its_own_circuits()
    {
        await using var broken = Create();
        await Open(broken);
        await using var other = Create();
        Assert.Null(await CodeOf(other));
    }
}
