using System.Collections.Concurrent;
using System.Diagnostics;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors.Tests;

/// <summary>All behaviors in the order that the guide recommends.</summary>
public sealed class TogetherTests
{
    private const string Secret = "s3cret";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(Action<IServiceCollection>? services = null) => new(
        static m => m
            .AddBehavior(typeof(LoggingBehavior<,>))
            .AddBehavior(typeof(AuditBehavior<,>))
            .AddBehavior(typeof(ValidationBehavior<,>))
            .AddBehavior(typeof(AuthorizationBehavior<,>))
            .AddBehavior(typeof(CachingBehavior<,>))
            .AddBehavior(typeof(CircuitBreakerBehavior<,>))
            .AddBehavior(typeof(ResilienceBehavior<,>)),
        s =>
        {
            s.Configure<RequestResilienceOptions>(static o => o.Delay = TimeSpan.Zero);
            s.AddSingleton<IValidator<Pay>>(new NameValidator<Pay>(static p => p.Name, "empty"));
            services?.Invoke(s);
        });

    [Fact]
    public async Task No_log_category_and_no_trace_ever_contains_content()
    {
        var everything = new Everything();
        var tags = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static _ => true,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => tags.Enqueue($"{a.DisplayName} {a.StatusDescription} {string.Join(',', a.TagObjects)} {string.Join(',', a.Events.SelectMany(static e => e.Tags))}"),
        };
        ActivitySource.AddActivityListener(listener);
        await using var app = Create(s => s.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).Services.AddSingleton<ILoggerProvider>(everything)));
        (app.Permissions.Granted["orders.write"], app.Permissions.Granted["orders.pay"]) = (PermissionResult.Granted, PermissionResult.Granted);
        app.Script.Run = static (call, _) => call switch
        {
            1 => throw new TimeoutException(Secret),
            2 => new(new Failure(FailureKind.Unavailable, "busy", Secret, [new(Secret, Secret, Secret)])),
            3 or 5 => new(call),
            4 => throw new InvalidOperationException(Secret),
            _ => new(new Failure(FailureKind.Conflict, "taken", Secret)),
        };
        await app.Send(new GetPrice(Secret), Token); // two retries, then a success
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new Pay(Secret), Token));
        await app.Send(new Pay(Secret), Token);
        await app.Send(new Pay(Secret), Token);
        await app.Send(new Pay(""), Token);
        Assert.Equal(6, app.Script.Calls);
        Assert.NotEmpty(everything.Entries);
        Assert.NotEmpty(tags);
        Assert.All(everything.Entries.Concat(tags).Concat(app.Audit.Entries.Select(static e => e.ToString())), static e => Assert.DoesNotContain(Secret, e, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_user_does_not_reach_the_cache_and_a_refused_command_leaves_it_alone()
    {
        await using var app = Create();
        await app.Send(new GetPrice("a"), Token);
        Assert.Equal(FailureKind.Forbidden, (await app.Send(new Pay("a"), Token)).Failure!.Kind);
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Equal("forbidden", Assert.Single(app.Audit.Entries).Reason);
    }

    private sealed class Everything : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Enqueue($"{formatter(state, exception)} {exception} {(state is IEnumerable<KeyValuePair<string, object?>> values ? string.Join(',', values) : "")}");

        public void Dispose()
        {
        }
    }
}
