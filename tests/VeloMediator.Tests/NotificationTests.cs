using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Tests;

public interface ITracedNotification : INotification;

public record OrderPlaced(int Id) : INotification;

public sealed record SpecialOrderPlaced(int Id) : OrderPlaced(Id);

[NotificationStrategy(PublishStrategy.SequentialContinueOnError)]
public sealed record OrderPaid(int Id) : INotification;

[NotificationStrategy(PublishStrategy.Parallel)]
public sealed record OrderShipped(int Id) : INotification;

[NotificationStrategy(PublishStrategy.Background)]
public sealed record OrderArchived(int Id) : INotification;

public readonly record struct StockChanged(int Id) : ITracedNotification;

public sealed record Unheard : INotification;

/// <summary>Has more handlers than the publisher calls one by one, before it goes on in a loop.</summary>
public sealed record Popular(int Id) : INotification;

internal abstract class PopularHandler(string name, Script script, ScopeId scope) : INotificationHandler<Popular>
{
    public ValueTask Handle(Popular notification, CancellationToken cancellationToken) => script.Handle(name, notification.Id, scope, cancellationToken);
}

internal sealed class PopularA(Script script, ScopeId scope) : PopularHandler("A", script, scope);

internal sealed class PopularB(Script script, ScopeId scope) : PopularHandler("B", script, scope);

internal sealed class PopularC(Script script, ScopeId scope) : PopularHandler("C", script, scope);

internal sealed class PopularD(Script script, ScopeId scope) : PopularHandler("D", script, scope);

internal sealed class PopularE(Script script, ScopeId scope) : PopularHandler("E", script, scope);

internal sealed class PopularF(Script script, ScopeId scope) : PopularHandler("F", script, scope);

internal sealed class PopularG(Script script, ScopeId scope) : PopularHandler("G", script, scope);

public sealed record Ping : INotification;

/// <summary>What the handlers of a test do, and what they saw. The key is "handler" or "handler:id".</summary>
public sealed class Script
{
    public ConcurrentQueue<string> Log { get; } = [];

    public ConcurrentQueue<Guid> Scopes { get; } = [];

    public Func<string, int, CancellationToken, ValueTask> Run { get; set; } = (_, _, _) => default;

    public ValueTask Handle(string name, int id, ScopeId scope, CancellationToken cancellationToken)
    {
        Log.Enqueue(name + id);
        Scopes.Enqueue(scope.Value);
        return Run(name, id, cancellationToken);
    }
}

public sealed class ScopeId
{
    public Guid Value { get; } = Guid.NewGuid();
}

internal sealed class HandlerA(Script script, ScopeId scope)
    : INotificationHandler<OrderPlaced>, INotificationHandler<OrderPaid>, INotificationHandler<OrderShipped>, INotificationHandler<OrderArchived>
{
    public ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) => script.Handle("A", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderPaid notification, CancellationToken cancellationToken) => script.Handle("A", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderShipped notification, CancellationToken cancellationToken) => script.Handle("A", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderArchived notification, CancellationToken cancellationToken) => script.Handle("A", notification.Id, scope, cancellationToken);
}

internal sealed class HandlerB(Script script, ScopeId scope)
    : INotificationHandler<OrderPlaced>, INotificationHandler<OrderPaid>, INotificationHandler<OrderShipped>, INotificationHandler<OrderArchived>
{
    ValueTask INotificationHandler<OrderPlaced>.Handle(OrderPlaced notification, CancellationToken cancellationToken) => script.Handle("B", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderPaid notification, CancellationToken cancellationToken) => script.Handle("B", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderShipped notification, CancellationToken cancellationToken) => script.Handle("B", notification.Id, scope, cancellationToken);

    public ValueTask Handle(OrderArchived notification, CancellationToken cancellationToken) => script.Handle("B", notification.Id, scope, cancellationToken);
}

internal sealed class StockHandler(Script script, ScopeId scope) : INotificationHandler<StockChanged>
{
    public ValueTask Handle(StockChanged notification, CancellationToken cancellationToken) => script.Handle("Stock", notification.Id, scope, cancellationToken);
}

[HandlerLifetime(Lifetime.Singleton)]
internal sealed class PingOne : INotificationHandler<Ping>
{
    public ValueTask Handle(Ping notification, CancellationToken cancellationToken) => default;
}

[HandlerLifetime(Lifetime.Singleton)]
internal sealed class PingTwo : INotificationHandler<Ping>
{
    public ValueTask Handle(Ping notification, CancellationToken cancellationToken) => default;
}

public sealed class NoteBehavior<TNotification>(Script script) : INotificationBehavior<TNotification>
    where TNotification : INotification
{
    public ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        script.Log.Enqueue("note");
        return next.Invoke(notification, cancellationToken);
    }
}

public sealed class TracedBehavior<TNotification>(Script script) : INotificationBehavior<TNotification>
    where TNotification : struct, ITracedNotification
{
    ValueTask INotificationBehavior<TNotification>.Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        script.Log.Enqueue("traced");
        return next.Invoke(notification, cancellationToken);
    }
}

public sealed class NotificationTests
{
    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("E")]
    [InlineData("F")]
    [InlineData("G")]
    [InlineData("ABCDEFG")]
    public async Task Many_handlers_run_one_after_another(string slow)
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var script = provider.GetRequiredService<Script>();
        var running = 0;
        script.Run = async (name, _, token) =>
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            if (slow.Contains(name, StringComparison.Ordinal))
            {
                await Task.Delay(1, token);
            }

            Interlocked.Decrement(ref running);
        };
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(new Popular(1), TestContext.Current.CancellationToken);
        Assert.Equal(["A1", "B1", "C1", "D1", "E1", "F1", "G1"], script.Log);
    }

    [Theory]
    [InlineData("A", 1)]
    [InlineData("C", 3)]
    [InlineData("F", 6)]
    [InlineData("G", 7)]
    public async Task The_first_error_stops_the_other_handlers(string failing, int calls)
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var script = provider.GetRequiredService<Script>();
        script.Run = (name, _, _) => name == failing ? ValueTask.FromException(new InvalidOperationException(name)) : default;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(new Popular(1), TestContext.Current.CancellationToken));
        Assert.Equal(failing, error.Message);
        Assert.Equal(calls, script.Log.Count);
    }

    private readonly Script _script = new();
    private readonly LogCollector _logs = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Log => string.Join(" ", _script.Log);

    private ServiceProvider Build(Action<MediatorBuilder>? configure = null)
        => Application.Build(configure, s => s.AddSingleton(_script).AddLogging(b => b.Services.AddSingleton<ILoggerProvider>(_ => new CollectingProvider(_logs))));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_publish_while_another_thread_builds_the_first_one_runs_each_handler_once(int handlers)
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
        object notification = handlers == 1 ? new StockChanged(1) : new OrderPlaced(1);
        await publisher.Publish(notification, Token);
        var script = provider.GetRequiredService<Script>();
        var expected = script.Log.ToArray();
        script.Log.Clear();

        // The state between the two writes of that thread. It lasts too short to meet it by chance, and it once ended the process.
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var table = (Array)publisher.GetType().GetField("Table", Fields)!.GetValue(publisher)!;
        var entry = table.Cast<object?>().Single(e => e?.GetType().GetGenericArguments() is [var type] && type == notification.GetType())!;
        entry.GetType().GetField("_sequential", Fields)!.SetValue(entry, null);

        await publisher.Publish(notification, Token);
        Assert.Equal(handlers, expected.Length);
        Assert.Equal(expected, script.Log);
    }

    [Fact]
    public async Task Sequential_handlers_share_the_scope_of_the_publisher()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(new OrderPlaced(1), Token);
        Assert.Equal("A1 B1", Log);
        Assert.Equal([scope.ServiceProvider.GetRequiredService<ScopeId>().Value], _script.Scopes.Distinct());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sequential_stops_at_the_first_error(bool isAsync)
    {
        _script.Run = Fail("A", isAsync);
        await using var provider = Build();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(provider, new OrderPlaced(1), Token));
        Assert.Equal("A1", Log);
    }

    [Fact]
    public async Task Sequential_waits_for_each_handler()
    {
        var gate = new TaskCompletionSource();
        _script.Run = (name, _, _) => name == "A" ? new(gate.Task) : default;
        await using var provider = Build();
        var publish = Publish(provider, new OrderPlaced(1), Token);
        Assert.Equal("A1", Log);
        gate.SetResult();
        await publish;
        Assert.Equal("A1 B1", Log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Continue_on_error_runs_all_and_collects_the_errors(bool isAsync)
    {
        _script.Run = Fail("A", isAsync);
        await using var provider = Build();
        var error = await Assert.ThrowsAsync<AggregateException>(() => Publish(provider, new OrderPaid(1), Token));
        Assert.IsType<InvalidOperationException>(Assert.Single(error.InnerExceptions));
        Assert.Equal("A1 B1", Log);
    }

    [Fact]
    public async Task Continue_on_error_stops_when_the_caller_cancels()
    {
        using var source = new CancellationTokenSource();
        _script.Run = (_, _, ct) =>
        {
            source.Cancel();
            ct.ThrowIfCancellationRequested();
            return default;
        };
        await using var provider = Build();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Publish(provider, new OrderPaid(1), source.Token));
        Assert.Equal("A1", Log);
    }

    [Fact]
    public async Task Parallel_handlers_run_at_the_same_time_in_their_own_scopes()
    {
        // Each handler waits for the other, so this can only end when both run.
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        _script.Run = async (name, _, _) =>
        {
            (name == "A" ? first : second).SetResult();
            await (name == "A" ? second : first).Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        };
        await using var provider = Build();
        await Publish(provider, new OrderShipped(1), Token);
        Assert.Equal(2, _script.Scopes.Distinct().Count());
    }

    [Fact]
    public async Task Parallel_collects_all_errors()
    {
        _script.Run = (name, _, _) => name == "A" ? throw new InvalidOperationException("A") : ValueTask.FromException(new TimeoutException("B"));
        await using var provider = Build();
        var error = await Assert.ThrowsAsync<AggregateException>(() => Publish(provider, new OrderShipped(1), Token));
        Assert.Equal(["A", "B"], error.InnerExceptions.Select(static e => e.Message));
    }

    [Fact]
    public async Task Parallel_reports_the_cancellation_of_the_caller()
    {
        using var source = new CancellationTokenSource();
        _script.Run = (_, _, ct) => new(Task.Delay(Timeout.Infinite, ct));
        await using var provider = Build();
        var publish = Publish(provider, new OrderShipped(1), source.Token);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publish);
    }

    [Fact]
    public async Task Parallel_reports_a_handler_that_canceled_itself()
    {
        _script.Run = (name, _, _) => name == "A" ? ValueTask.FromCanceled(new CancellationToken(true)) : default;
        await using var provider = Build();
        var error = await Assert.ThrowsAsync<AggregateException>(() => Publish(provider, new OrderShipped(1), Token));
        Assert.IsType<TaskCanceledException>(Assert.Single(error.InnerExceptions));
    }

    [Fact]
    public async Task Background_returns_at_once_and_logs_errors_without_content()
    {
        var gate = new TaskCompletionSource();
        _script.Run = async (name, _, _) =>
        {
            await gate.Task;
            if (name == "A")
            {
                throw new InvalidOperationException("broken");
            }
        };
        await using var provider = Build();
        await Publish(provider, new OrderArchived(4711), Token);
        Assert.Empty(_logs.Entries);
        gate.SetResult();
        await Stop(provider);
        Assert.Equal("A4711 B4711", Log);
        Assert.Equal(2, _script.Scopes.Distinct().Count());
        var (level, message, exception) = Assert.Single(_logs.Entries);
        Assert.Equal((LogLevel.Error, "broken"), (level, exception?.Message));
        Assert.Contains(nameof(HandlerA), message, StringComparison.Ordinal);
        Assert.DoesNotContain("4711", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Background_does_not_inherit_the_token_or_the_context_of_the_publisher()
    {
        using var source = new CancellationTokenSource();
        var local = new AsyncLocal<string?> { Value = "request" };
        var seen = "";
        var done = new TaskCompletionSource();
        _script.Run = async (name, _, ct) =>
        {
            await Task.Yield();
            seen += $"{local.Value ?? "none"}/{ct.IsCancellationRequested} ";
            if (name == "B")
            {
                done.SetResult();
            }
        };
        await using var provider = Build();
        await Publish(provider, new OrderArchived(1), source.Token);
        await source.CancelAsync();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal("none/False none/False ", seen);
    }

    [Fact]
    public async Task A_full_background_queue_makes_the_publisher_wait()
    {
        var gate = new TaskCompletionSource();
        _script.Run = (_, _, _) => new(gate.Task);
        await using var provider = Build(m => m.ConfigureBackground(o => o.Capacity = 1));
        await Publish(provider, new OrderArchived(1), Token);
        await WaitFor(() => !_script.Log.IsEmpty); // 1 is with the handler, so 2 fills the queue
        await Publish(provider, new OrderArchived(2), Token);
        var third = Publish(provider, new OrderArchived(3), Token);
        using (var source = new CancellationTokenSource(50))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Publish(provider, new OrderArchived(4), source.Token));
        }

        Assert.False(third.IsCompleted);
        gate.SetResult();
        await third.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await Stop(provider);
        Assert.Equal("A1 B1 A2 B2 A3 B3", Log);
    }

    [Fact]
    public async Task A_background_handler_may_publish_into_a_full_queue()
    {
        ServiceProvider? provider = null;
        _script.Run = async (name, id, ct) =>
        {
            if (id == 1 && name == "A")
            {
                for (var i = 2; i < 6; i++)
                {
                    await Publish(provider!, new OrderArchived(i), ct);
                }
            }
        };
        provider = Build(m => m.ConfigureBackground(o => o.Capacity = 1));
        await Publish(provider, new OrderArchived(1), Token);
        await WaitFor(() => _script.Log.Count == 10); // before the shutdown, which would end any waiting
        await Stop(provider);
        await provider.DisposeAsync();
    }

    [Fact]
    public async Task The_host_waits_for_the_queue_but_not_for_ever()
    {
        _script.Run = (_, _, ct) => new(Task.Delay(Timeout.Infinite, ct));
        await using var provider = Build(m => m.ConfigureBackground(o => o.ShutdownTimeout = TimeSpan.FromMilliseconds(100)));
        var host = Assert.Single(provider.GetServices<IHostedService>());
        await host.StartAsync(Token);
        await Publish(provider, new OrderArchived(1), Token);
        await WaitFor(() => !_script.Log.IsEmpty);
        await Publish(provider, new OrderArchived(2), Token);
        var time = Stopwatch.StartNew();
        await host.StopAsync(Token);
        Assert.InRange(time.Elapsed, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(10));
        await WaitFor(() => _logs.Entries.Any(static e => e.Message.Contains("before 1 background", StringComparison.Ordinal)));
        Assert.All(_logs.Entries, static e => Assert.Equal(LogLevel.Warning, e.Level));
    }

    [Fact]
    public async Task Disposing_the_provider_stops_the_queue_and_reports_what_is_lost()
    {
        _script.Run = (_, _, ct) => new(Task.Delay(Timeout.Infinite, ct));
        var provider = Build();
        await Publish(provider, new OrderArchived(1), Token);
        await WaitFor(() => !_script.Log.IsEmpty);
        await Publish(provider, new OrderArchived(2), Token);
        await provider.DisposeAsync();
        await WaitFor(() => _logs.Entries.Count == 3); // both handlers of 1 were stopped, and 2 is lost
        Assert.All(_logs.Entries, static e => Assert.Equal(LogLevel.Warning, e.Level));
        Assert.Equal("A1", Log);
    }

    [Fact]
    public async Task An_error_during_the_shutdown_is_still_logged_as_one()
    {
        _script.Run = async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct).ContinueWith(static _ => { }, TaskScheduler.Default);
            throw new InvalidOperationException();
        };
        var provider = Build();
        await Publish(provider, new OrderArchived(1), Token);
        await WaitFor(() => !_script.Log.IsEmpty);
        await provider.DisposeAsync();
        await WaitFor(() => _logs.Entries.Any(static e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException));
    }

    [Fact]
    public async Task A_notification_after_the_shutdown_is_handled_by_the_publisher()
    {
        await using var provider = Build();
        await Stop(provider);
        await Publish(provider, new OrderArchived(1), Token);
        Assert.Equal("A1 B1", Log);
    }

    [Fact]
    public void The_queue_exists_only_when_a_notification_needs_it()
        => Assert.DoesNotContain(new ServiceCollection().AddMediator(static _ => { }), static s => s.ServiceType == typeof(IHostedService));

    [Fact]
    public async Task Behaviors_run_around_each_handler_and_respect_their_constraints()
    {
        await using var provider = Build(m => m.AddBehavior(typeof(NoteBehavior<>)).AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(TracedBehavior<>)));
        await Publish(provider, new OrderPlaced(1), Token);
        Assert.Equal("note A1 note B1", Log);
        _script.Log.Clear();
        await Publish(provider, new StockChanged(2), Token);
        Assert.Equal("note traced Stock2", Log);
    }

    [Fact]
    public async Task The_exact_type_decides_which_handlers_run()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        OrderPlaced derived = new SpecialOrderPlaced(1);
        await mediator.Publish(derived, Token);
        await mediator.Publish(new Unheard(), Token);
        await mediator.Publish((object)new Unheard(), Token);
        Assert.Empty(_script.Log);
        INotification unknown = new OrderPlaced(2);
        await mediator.Publish(unknown, Token);
        await mediator.Publish((object)new StockChanged(3), Token);
        Assert.Equal("A2 B2 Stock3", Log);
    }

    [Fact]
    public async Task Wrong_messages_are_refused_with_an_explanation()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
#pragma warning disable VMED013, VMED021 // The run time checks are tested here.
        Assert.Contains("is not a notification", (await Assert.ThrowsAsync<ArgumentException>(async () => await mediator.Publish("text", Token))).Message, StringComparison.Ordinal);
        Assert.Contains("is not a notification", (await Assert.ThrowsAsync<ArgumentException>(async () => await mediator.Publish((object)new Plain(), Token))).Message, StringComparison.Ordinal);
        Assert.Contains("Use Publish", (await Assert.ThrowsAsync<ArgumentException>(async () => await mediator.Send((object)new OrderPlaced(1), Token))).Message, StringComparison.Ordinal);
#pragma warning restore VMED013, VMED021
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await mediator.Publish<OrderPlaced>(null!, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await mediator.Publish((object)null!, Token));
    }

    [Fact]
    public async Task Only_strategies_with_their_own_scope_can_be_used_from_the_root()
    {
        await using var provider = Build();
        var root = provider.GetRequiredService<IPublisher>();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await root.Publish(new OrderPlaced(1), Token));
        await root.Publish(new OrderShipped(1), Token);
        await root.Publish(new Ping(), Token);
        Assert.Equal(2, _script.Log.Count);
    }

    [Fact]
    public async Task A_behavior_can_be_tested_without_a_container()
    {
        var called = false;
        await new NoteBehavior<OrderPlaced>(_script).Handle(new(1), NotificationPipeline<OrderPlaced>.From((_, _) =>
        {
            called = true;
            return default;
        }), Token);
        Assert.True(called);
    }

    private static Func<string, int, CancellationToken, ValueTask> Fail(string handler, bool isAsync) => async (name, _, _) =>
    {
        if (isAsync)
        {
            await Task.Yield();
        }

        if (name == handler)
        {
            throw new InvalidOperationException(name);
        }
    };

    private static async Task Publish<TNotification>(ServiceProvider provider, TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(notification, cancellationToken);
    }

    private static Task Stop(ServiceProvider provider) => provider.GetServices<IHostedService>().Single().StopAsync(Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10, Token);
        }

        Assert.True(condition());
    }

    private sealed class LogCollector : ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Enqueue((logLevel, formatter(state, exception), exception));
    }

    private sealed class CollectingProvider(LogCollector logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => logs;

        public void Dispose()
        {
        }
    }
}
