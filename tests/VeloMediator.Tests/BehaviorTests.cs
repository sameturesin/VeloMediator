using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public sealed class BehaviorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Behaviors_run_in_the_order_added_and_respect_their_constraints()
    {
        await using var provider = Application.Build(m => m
            .AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(AuditBehavior<,>)).AddBehavior(typeof(CommandBehavior<,>)).AddBehavior(typeof(QueryBehavior<,>)));
        Assert.Equal("log > audit > command > handler", (await provider.Send(new Rename(1), Token)).Trace);
        Assert.Equal("log > query > handler", (await provider.Send(new GetName(1), Token)).Trace);
        Assert.Equal("log", (await provider.Send(new Plain(), Token)).Trace);
    }

    [Fact]
    public async Task Each_provider_keeps_its_own_composition()
    {
        await using var first = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(CommandBehavior<,>)));
        await using var second = Application.Build(m => m.AddBehavior(typeof(CommandBehavior<,>)).AddBehavior(typeof(LogBehavior<,>)));
        await Parallel.ForAsync(0, 500, Token, async (i, ct) =>
        {
            Assert.Equal("log > command > handler", (await first.Send(new Rename(i), ct)).Trace);
            Assert.Equal("command > log > handler", (await second.Send(new Rename(i), ct)).Trace);
        });
    }

    [Fact]
    public async Task Next_can_be_invoked_again()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(RetryBehavior<,>)).AddBehavior(typeof(CommandBehavior<,>)));
        Assert.Equal("first > command > handler > second > command > handler", (await provider.Send(new Rename(1), Token)).Trace);
    }

    [Fact]
    public async Task A_behavior_that_answers_early_does_not_create_the_handler()
    {
        // The dependency of the handler throws in its constructor, so this passes only when the handler is never created.
        await using var provider = Application.Build(m => m.AddBehavior(typeof(ShortCircuitBehavior<,>)));
        Assert.Equal(0, (await provider.Send(new UsesFlaky(), Token)).Response);
    }

    [Theory]
    [InlineData(ServiceLifetime.Transient)]
    [InlineData(ServiceLifetime.Scoped)]
    public async Task Behaviors_may_use_scoped_services(ServiceLifetime lifetime)
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>), lifetime));
        Assert.Equal("log > handler", (await provider.Send(new GetName(1), Token)).Trace);
        Assert.Equal("log", (await provider.Send(new CountNames(), Token)).Trace);
    }

    [Fact]
    public void Wrong_registrations_are_refused()
    {
        var services = new ServiceCollection();
        services.AddMediator(m =>
        {
            var hidden = typeof(Dictionary<,>);
#pragma warning disable VMED008 // The run-time check is under test.
            Assert.Throws<MediatorConfigurationException>(() => m.AddBehavior(hidden));
#pragma warning restore VMED008
            m.AddBehavior(typeof(LogBehavior<,>));
            Assert.Throws<MediatorConfigurationException>(() => m.AddBehavior(typeof(LogBehavior<,>)));
            m.AddModule<TestModule>().AddModule<TestModule>();
        });
        Assert.Throws<MediatorConfigurationException>(() => services.AddMediator(_ => { }));
    }

    [Fact]
    public async Task A_behavior_can_be_tested_without_a_container()
    {
        var trace = new Trace();
        var behavior = new LogBehavior<GetName, string>(trace);
        var response = await behavior.Handle(new(1), RequestPipeline<GetName, string>.From((r, _) => new($"fake {r.Id}")), Token);
        Assert.Equal(("fake 1", "log"), (response, trace.ToString()));
    }
}
