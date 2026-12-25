using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Tests;

public sealed record Fixed : IStreamQuery<int>;

[HandlerLifetime(Lifetime.Singleton)]
internal sealed class FixedHandler : IStreamQueryHandler<Fixed, int>
{
    public IAsyncEnumerable<int> Handle(Fixed query, CancellationToken cancellationToken) => AsyncEnumerable.Range(1, 2);
}

/// <summary>Cases that mutation testing showed to be unguarded.</summary>
[Collection(typeof(RunsAlone))]
public sealed class GuardTests
{
    private readonly Script _script = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ServiceProvider Build(Action<MediatorBuilder>? configure = null, Action<IServiceCollection>? services = null)
        => Application.Build(configure, s =>
        {
            s.AddSingleton(_script);
            services?.Invoke(s);
        });

    [Fact]
    public void Wrong_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>("services", static () => ((IServiceCollection)null!).AddMediator(static _ => { }));
        Assert.Throws<ArgumentNullException>("configure", static () => new ServiceCollection().AddMediator(null!));
        new ServiceCollection().AddMediator(static m =>
        {
#pragma warning disable VMED008 // The run-time check is under test.
            Assert.Throws<ArgumentNullException>("behaviorType", () => m.AddBehavior(null!));
#pragma warning restore VMED008
            Assert.Throws<ArgumentNullException>("configure", () => m.ConfigureBackground(null!));
            m.ConfigureBackground(static o =>
            {
                Assert.Equal((1000, TimeSpan.FromSeconds(30)), (o.Capacity, o.ShutdownTimeout));
                Assert.Contains("at least 1", Assert.Throws<ArgumentOutOfRangeException>("value", () => o.Capacity = 0).Message, StringComparison.Ordinal);
                o.Capacity = 1;
            });
        });
    }

    [Fact]
    public async Task Singleton_pipelines_of_every_kind_work_from_the_root_until_a_behavior_needs_a_scope()
    {
        await using var plain = Build();
        var mediator = plain.GetRequiredService<IMediator>();
        Assert.Equal(2, await mediator.Stream(new Fixed(), Token).CountAsync(Token));
        await mediator.Publish(new Ping(), Token);

        await using var singleton = Build(static m => m.AddBehavior(typeof(NoteBehavior<>), ServiceLifetime.Singleton));
        await singleton.GetRequiredService<IMediator>().Publish(new Ping(), Token);
        Assert.Equal(["note", "note"], _script.Log);

        await using var transient = Build(static m => m.AddBehavior(typeof(NoteBehavior<>)).AddBehavior(typeof(StreamLog<,>)));
        mediator = transient.GetRequiredService<IMediator>();
        var publish = await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.Publish(new Ping(), Token));
        var stream = await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.Stream(new Fixed(), Token).CountAsync(Token));
        Assert.All([publish, stream], static e => Assert.Contains("was sent from the root service provider", e.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void Foreground_notifications_need_no_queue()
    {
        var services = new ServiceCollection().AddMediator(static m =>
            m.AddNotification<Ping, PingOne>(ServiceLifetime.Singleton, PublishStrategy.Parallel, static () => null!));
        Assert.DoesNotContain(services, static s => s.ServiceType == typeof(IHostedService));
    }

    [Theory]
    [InlineData(ServiceLifetime.Transient, 2)]
    [InlineData(ServiceLifetime.Scoped, 2)]
    [InlineData(ServiceLifetime.Singleton, 1)]
    public async Task A_behavior_lives_as_long_as_registered(ServiceLifetime lifetime, int objects)
    {
        await using var provider = Build(m => m.AddBehavior(typeof(CountedNote<>), lifetime));
        for (var i = 0; i < 2; i++)
        {
            await using var scope = provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(new StockChanged(1), Token);
        }

        Assert.Equal(objects, _script.Log.Where(static l => l.StartsWith("object", StringComparison.Ordinal)).Distinct().Count());
    }

    [Fact]
    public async Task Every_error_is_collected_in_the_order_of_the_handlers()
    {
        _script.Run = static (name, _, _) => throw new InvalidOperationException(name);
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
        var error = await Assert.ThrowsAsync<AggregateException>(async () => await publisher.Publish(new OrderPaid(1), Token));
        Assert.Equal(["A", "B"], error.InnerExceptions.Select(static e => e.Message));
    }

    [Fact]
    public async Task Only_the_cancellation_of_the_caller_counts_as_one()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();

        // A handler gave up on its own.
        _script.Run = static (_, _, _) => throw new OperationCanceledException();
        Assert.Equal(2, (await Assert.ThrowsAsync<AggregateException>(async () => await publisher.Publish(new OrderPaid(1), Token))).InnerExceptions.Count);

        // The caller canceled, but the handler failed for another reason.
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        _script.Run = static (_, _, _) => throw new InvalidOperationException();
        Assert.Equal(2, (await Assert.ThrowsAsync<AggregateException>(async () => await publisher.Publish(new OrderPaid(1), source.Token))).InnerExceptions.Count);
    }

    [Fact]
    public async Task Disposing_an_empty_queue_cancels_the_running_handler_and_reports_no_loss()
    {
        var logs = new List<string>();
        var stopped = new TaskCompletionSource();
        _script.Run = async (_, _, ct) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                stopped.SetResult();
                throw;
            }
        };
        var provider = Build(null, s => s.AddLogging(b => b.Services.AddSingleton<ILoggerProvider>(new Collector(logs))));
        await provider.GetRequiredService<IPublisher>().Publish(new OrderArchived(1), Token);
        while (_script.Log.IsEmpty)
        {
            await Task.Delay(5, Token);
        }

        await provider.DisposeAsync();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        lock (logs)
        {
            Assert.DoesNotContain(logs, static l => l.Contains("background notification", StringComparison.Ordinal) && l.Contains("before", StringComparison.Ordinal));
        }

        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<IHostedService>());
    }

    [Fact]
    public async Task The_instrument_is_described_for_dashboards()
    {
        Instrument? found = null;
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Name == "velomediator.message.duration")
                {
                    found = instrument;
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        var kinds = new List<object?>();
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) => kinds.Add(tags.ToArray().Single(static t => t.Key == "velomediator.message.kind").Value));
        listener.Start();
        await using var provider = Build();
        await provider.Send(new Plain(), Token);
        await provider.Send(new CountNames(), Token);
        var histogram = Assert.IsType<Histogram<double>>(found);
        Assert.Equal(("VeloMediator", "s"), (histogram.Meter.Name, histogram.Unit));
        Assert.False(string.IsNullOrEmpty(histogram.Description));
        Assert.Contains(0.005, histogram.Advice!.HistogramBucketBoundaries!);
        Assert.Equal(["request", "query"], kinds);
    }

    private sealed class Collector(List<string> logs) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName)
        {
            Assert.Equal("VeloMediator.Background", categoryName);
            return this;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (logs)
            {
                logs.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }
}

public sealed class CountedNote<TNotification>(Script script) : INotificationBehavior<TNotification>
    where TNotification : INotification
{
    private readonly string _id = string.Create(CultureInfo.InvariantCulture, $"object {Guid.NewGuid()}");

    public ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        script.Log.Enqueue(_id);
        return next.Invoke(notification, cancellationToken);
    }
}
