using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

/// <summary>What other packages can ask the application, for example the outbox and the tools for AI models.</summary>
[Collection(typeof(RunsAlone))] // a listener for activities sees all tests
public sealed class CatalogTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queries_are_listed_with_their_response_and_nothing_else()
    {
        await using var provider = Application.Build();
        var queries = provider.GetRequiredService<IQueryCatalog>().Queries;
        Assert.Equal((typeof(string), typeof(int)), (queries[typeof(GetName)], queries[typeof(CountNames)]));
        Assert.All((Type[])[typeof(Rename), typeof(Plain), typeof(Numbers), typeof(OrderPlaced)], t => Assert.False(queries.ContainsKey(t), t.Name));
    }

    [Fact]
    public async Task Notifications_are_listed_without_the_requests()
    {
        await using var provider = Application.Build();
        var catalog = provider.GetRequiredService<INotificationCatalog>();
        Assert.Contains(typeof(OrderPlaced), catalog.Notifications);
        Assert.DoesNotContain(typeof(GetName), catalog.Notifications);
        Assert.Equal([typeof(HandlerA), typeof(HandlerB)], catalog.ListenersOf(typeof(OrderPlaced)).Select(static l => l.Handler));
        Assert.Empty(catalog.ListenersOf(typeof(Unheard)));
    }

    /// <summary>Also for a notification whose strategy is another one: each handler is called alone, in the scope that is given.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_handler_runs_alone_with_the_behaviors_in_front_of_it(bool isTraced)
    {
        List<Activity> activities = [];
        using var listener = new ActivityListener
        {
            ShouldListenTo = static s => s.Name == "VeloMediator",
            Sample = static (ref _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.DisplayName == "Handle OrderShipped")
                {
                    lock (activities)
                    {
                        activities.Add(a);
                    }
                }
            },
        };
        if (isTraced)
        {
            ActivitySource.AddActivityListener(listener);
        }

        await using var provider = Application.Build(static m => m.AddBehavior(typeof(NoteBehavior<>)));
        await using var scope = provider.CreateAsyncScope();
        var origin = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        await provider.GetRequiredService<INotificationCatalog>().ListenersOf(typeof(OrderShipped))[1].Invoke(scope.ServiceProvider, new OrderShipped(7), origin, Token);

        var script = provider.GetRequiredService<Script>();
        Assert.Equal(["note", "B7"], script.Log);
        Assert.Equal(scope.ServiceProvider.GetRequiredService<ScopeId>().Value, Assert.Single(script.Scopes));
        Assert.Equal(isTraced ? 1 : 0, activities.Count(a => a.TraceId == origin.TraceId));
    }
}
