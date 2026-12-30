using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace VeloMediator.Tests;

/// <summary>Listeners see the whole process, so these tests may not run beside the tests that measure memory.</summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class RunsAlone;

[Collection(typeof(RunsAlone))]
public sealed class TelemetryTests : IDisposable
{
    private readonly ConcurrentQueue<Activity> _activities = [];
    private readonly ConcurrentQueue<(double Value, Dictionary<string, object?> Tags)> _durations = [];
    private readonly ActivityListener _listener;
    private readonly MeterListener _meter = new();
    private readonly ActivitySource _test = new("Test");

    public TelemetryTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = static s => s.Name is "VeloMediator" or "Test",
            Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _activities.Enqueue,
        };
        ActivitySource.AddActivityListener(_listener);
        _meter.InstrumentPublished = static (instrument, listener) =>
        {
            if (instrument.Meter.Name == "VeloMediator")
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _meter.SetMeasurementEventCallback<double>((_, value, tags, _) => _durations.Enqueue((value, tags.ToArray().ToDictionary(static t => t.Key, static t => t.Value))));
        _meter.Start();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _listener.Dispose();
        _meter.Dispose();
        _test.Dispose();
    }

    [Fact]
    public async Task A_send_is_traced_and_measured_without_its_content()
    {
        await using var provider = Application.Build();
        Assert.Equal("name 4711", (await provider.Send(new GetName(4711), Token)).Response);
        var activity = Assert.Single(_activities);
        Assert.Equal(("Send GetName", ActivityStatusCode.Unset), (activity.DisplayName, activity.Status));
        Assert.Equal("VeloMediator.Tests.GetName", activity.GetTagItem("velomediator.message.type"));
        Assert.Equal("query", activity.GetTagItem("velomediator.message.kind"));
        Assert.DoesNotContain(activity.TagObjects, static t => t.Value?.ToString()?.Contains("4711", StringComparison.Ordinal) == true);
        var (value, tags) = Assert.Single(_durations);
        Assert.InRange(value, 0, 60);
        Assert.Equal(["velomediator.message.kind", "velomediator.message.type"], tags.Keys.Order());
    }

    [Fact]
    public async Task A_failure_names_the_exception_but_not_its_text()
    {
        await using var provider = Application.Build();
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Send(new Rename(-1), Token));
        var activity = Assert.Single(_activities);
        Assert.Equal((ActivityStatusCode.Error, null), (activity.Status, activity.StatusDescription));
        Assert.Equal("System.InvalidOperationException", activity.GetTagItem("error.type"));
        Assert.Empty(activity.Events);
        Assert.Equal("System.InvalidOperationException", Assert.Single(_durations).Tags["error.type"]);
    }

    [Theory]
    [InlineData(FailureKind.Validation, "validation", ActivityStatusCode.Unset)]
    [InlineData(FailureKind.Unauthorized, "unauthorized", ActivityStatusCode.Unset)]
    [InlineData(FailureKind.Forbidden, "forbidden", ActivityStatusCode.Unset)]
    [InlineData(FailureKind.NotFound, "not_found", ActivityStatusCode.Unset)]
    [InlineData(FailureKind.Conflict, "conflict", ActivityStatusCode.Unset)]
    [InlineData(FailureKind.Unavailable, "unavailable", ActivityStatusCode.Error)]
    [InlineData(FailureKind.Unexpected, "unexpected", ActivityStatusCode.Error)]
    public async Task A_failure_without_an_exception_shows_its_kind_and_no_text(FailureKind kind, string expected, ActivityStatusCode status)
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        await sender.Send(new Refuse(kind), Token);
        await sender.Send((object)new Refuse(kind), Token);
        await Assert.ThrowsAsync<RequestFailedException>(async () => await sender.Send(new RefuseLoudly(kind), Token));
        Assert.Equal((3, 3), (_activities.Count, _durations.Count));
        Assert.All(_activities, a =>
        {
            Assert.Equal((expected, status, null), (a.GetTagItem("velomediator.failure.kind"), a.Status, a.StatusDescription));
            Assert.DoesNotContain(a.TagObjects, static t => t.Value?.ToString()?.Contains("private", StringComparison.Ordinal) == true);
        });
        Assert.All(_durations, d => Assert.Equal(expected, d.Tags["velomediator.failure.kind"]));
        Assert.Equal([null, null, "VeloMediator.RequestFailedException"], _activities.Select(static a => a.GetTagItem("error.type")));
        Assert.Equal([false, false, true], _durations.Select(static d => d.Tags.ContainsKey("error.type")));
    }

    [Fact]
    public async Task A_failed_publish_and_a_failed_stream_are_errors()
    {
        await using var provider = Application.Build();
        provider.GetRequiredService<Script>().Run = static (_, _, _) => throw new InvalidOperationException("private text");
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.Publish(new OrderPlaced(1), Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await mediator.Stream(new Numbers(1), new CancellationToken(true)).CountAsync(CancellationToken.None));
        Assert.Equal([("Publish OrderPlaced", ActivityStatusCode.Error), ("Stream Numbers", ActivityStatusCode.Unset)], _activities.Select(static a => (a.DisplayName, a.Status)));
        Assert.Equal(["System.InvalidOperationException", "canceled"], _durations.Select(static d => d.Tags["error.type"]));
    }

    [Fact]
    public async Task A_cancellation_by_the_caller_is_not_an_error()
    {
        await using var provider = Application.Build();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.Send(new GetName(1), new CancellationToken(true)));
        var activity = Assert.Single(_activities);
        Assert.Equal(ActivityStatusCode.Unset, activity.Status);
        Assert.Equal(true, activity.GetTagItem("velomediator.canceled"));
        Assert.Equal("canceled", Assert.Single(_durations).Tags["error.type"]);
    }

    [Fact]
    public async Task Everything_else_is_an_error_even_near_a_cancellation()
    {
        await using var provider = Application.Build();
        provider.GetRequiredService<Script>().Run = static (_, _, _) => throw new OperationCanceledException();
        await using var scope = provider.CreateAsyncScope();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(new OrderPlaced(1), Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Send(new Rename(-1), new CancellationToken(true)));
        Assert.All(_activities, static a => Assert.Equal(ActivityStatusCode.Error, a.Status));
        Assert.Equal(["System.OperationCanceledException", "System.InvalidOperationException"], _durations.Select(static d => d.Tags["error.type"]));
    }

    [Fact]
    public async Task Work_inside_a_stream_belongs_to_its_activity_after_each_item()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(InnerActivity<,>)));
        await using var scope = provider.CreateAsyncScope();
        var items = new List<int>();
        await foreach (var item in scope.ServiceProvider.GetRequiredService<ISender>().Stream(new Numbers(3), Token))
        {
            items.Add(item);
            Assert.Null(Activity.Current);
        }

        Assert.Equal([0, 1, 2], items);
        var stream = _activities.Single(static a => a.DisplayName == "Stream Numbers");
        var inner = _activities.Where(static a => a.DisplayName == "item").ToArray();
        Assert.Equal(3, inner.Length);
        Assert.All(inner, a => Assert.Equal(stream.SpanId, a.ParentSpanId));
        Assert.Equal("stream", Assert.Single(_durations).Tags["velomediator.message.kind"]);
    }

    [Fact]
    public async Task A_background_handler_belongs_to_the_trace_of_the_publisher()
    {
        await using var provider = Application.Build();
        string trace;
        using (var request = _test.StartActivity("request"))
        {
            trace = request!.TraceId.ToString();
            await provider.GetRequiredService<IPublisher>().Publish(new OrderArchived(1), Token);
        }

        await provider.GetServices<IHostedService>().Single().StopAsync(Token);
        Assert.Equal(["Handle OrderArchived", "Handle OrderArchived", "Publish OrderArchived", "request"], _activities.Select(static a => a.DisplayName).Order());
        Assert.All(_activities, a => Assert.Equal(trace, a.TraceId.ToString()));
    }

    [Fact]
    public async Task Every_entry_point_is_measured()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        await mediator.Send((object)new Rename(1), Token);
        await mediator.Publish(new StockChanged(1), Token);
        await mediator.Publish((object)new StockChanged(1), Token);
        await mediator.Publish(new Unheard(), Token);
        Assert.Equal(["command", "notification", "notification"], _durations.Select(static d => d.Tags["velomediator.message.kind"]));
    }
}

public sealed record Refuse(FailureKind Kind) : ICommand<Outcome>;

public sealed record RefuseLoudly(FailureKind Kind) : ICommand<Unit>;

internal sealed class RefuseHandler : IRequestHandler<Refuse, Outcome>, IRequestHandler<RefuseLoudly, Unit>
{
    public ValueTask<Outcome> Handle(Refuse request, CancellationToken cancellationToken) => new(new Outcome(new Failure(request.Kind, "private.code", "private text")));

    public ValueTask<Unit> Handle(RefuseLoudly request, CancellationToken cancellationToken) => throw new RequestFailedException(new Failure(request.Kind, "private.code", "private text"));
}

public sealed class InnerActivity<TQuery, T> : IStreamBehavior<TQuery, T>, IDisposable
    where TQuery : IStreamQuery<T>
{
    private readonly ActivitySource _source = new("Test");

    public void Dispose() => _source.Dispose();

    public IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken) => next.Invoke(query, cancellationToken).Select(item =>
    {
        using var activity = _source.StartActivity("item");
        return item;
    });
}
