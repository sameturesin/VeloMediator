using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public sealed record Numbers(int Count) : IStreamQuery<int>;

public sealed record AuditedNumbers(int Count) : IStreamQuery<string>, IAuditable;

internal sealed class NumbersHandler(Trace trace) : IStreamQueryHandler<Numbers, int>, IStreamQueryHandler<AuditedNumbers, string>
{
    public async IAsyncEnumerable<int> Handle(Numbers query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        trace.Steps.Add("start");
        try
        {
            for (var i = 0; i < query.Count; i++)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return i;
            }
        }
        finally
        {
            trace.Steps.Add("end");
        }
    }

    IAsyncEnumerable<string> IStreamQueryHandler<AuditedNumbers, string>.Handle(AuditedNumbers query, CancellationToken cancellationToken)
        => Handle(new Numbers(query.Count), cancellationToken).Select(static i => $"#{i}");
}

public sealed class StreamLog<TQuery, T>(Trace trace) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    public async IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var item in next.Invoke(query, cancellationToken))
        {
            count++;
            yield return item;
        }

        trace.Steps.Add($"{count} items");
    }
}

public sealed class StreamAudit<TQuery, T>(Trace trace) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>, IAuditable
{
    public IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("audit");
        return next.Invoke(query, cancellationToken);
    }
}

public sealed class StreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Items_arrive_one_by_one_and_the_handler_ends_when_the_reader_stops()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var trace = scope.ServiceProvider.GetRequiredService<Trace>();
        var items = scope.ServiceProvider.GetRequiredService<ISender>().Stream(new Numbers(int.MaxValue), Token);
        Assert.Empty(trace.Steps);
        Assert.Equal([0, 1, 2], await items.Take(3).ToListAsync(Token));
        Assert.Equal("start > end", trace.ToString());
    }

    [Fact]
    public async Task Behaviors_run_around_the_stream_and_respect_their_constraints()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(StreamLog<,>)).AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(StreamAudit<,>)));
        await using var scope = provider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var trace = scope.ServiceProvider.GetRequiredService<Trace>();
        Assert.Equal([0, 1], await sender.Stream(new Numbers(2), Token).ToListAsync(Token));
        Assert.Equal("start > end > 2 items", trace.ToString());
        trace.Steps.Clear();
        Assert.Equal(["#0"], await sender.Stream(new AuditedNumbers(1), Token).ToListAsync(Token));
        Assert.Equal("audit > start > end > 1 items", trace.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Both_ways_to_pass_a_token_cancel(bool withCancellation)
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(StreamLog<,>)));
        await using var scope = provider.CreateAsyncScope();
        using var source = new CancellationTokenSource();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var items = withCancellation ? sender.Stream(new Numbers(int.MaxValue), Token).WithCancellation(source.Token) : sender.Stream(new Numbers(int.MaxValue), source.Token).WithCancellation(Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in items)
            {
                if (item == 2)
                {
                    await source.CancelAsync();
                }
            }
        });
        Assert.Equal("start > end", scope.ServiceProvider.GetRequiredService<Trace>().ToString());
    }

    [Fact]
    public async Task Wrong_use_is_refused_with_an_explanation()
    {
        await using var provider = Application.Build();
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ISender>().Stream(new Numbers(1), Token));
        Assert.Throws<ArgumentNullException>(() => provider.GetRequiredService<ISender>().Stream<int>(null!, Token));
#pragma warning disable VMED013 // The run time check is tested here.
        var error = await Assert.ThrowsAsync<ArgumentException>(async () => await provider.GetRequiredService<ISender>().Send((object)new Numbers(1), Token));
#pragma warning restore VMED013
        Assert.Contains("Stream", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_behavior_can_be_tested_without_a_container()
    {
        var trace = new Trace();
        var items = new StreamLog<Numbers, int>(trace).Handle(new(2), StreamPipeline<Numbers, int>.From(static (q, _) => AsyncEnumerable.Range(0, q.Count)), Token);
        Assert.Equal([0, 1], await items.ToListAsync(Token));
        Assert.Equal("2 items", trace.ToString());
    }
}
