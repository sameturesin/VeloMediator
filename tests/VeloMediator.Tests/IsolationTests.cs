using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public sealed class IsolationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_failing_constructor_affects_only_its_message_and_is_tried_again()
    {
        await using var provider = Application.Build();
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Send(new UsesFlaky(), Token));
        Assert.Equal(42, (await provider.Send(new CountNames(), Token)).Response);
        provider.GetRequiredService<FlakySwitch>().Fail = false;
        Assert.Equal(7, (await provider.Send(new UsesFlaky(), Token)).Response);
    }

    [Fact]
    public async Task The_root_provider_may_send_only_singleton_pipelines()
    {
        await using var provider = Application.Build();
        var sender = provider.GetRequiredService<ISender>();
        Assert.Equal(42, await sender.Send(new CountNames(), Token));
        for (var i = 0; i < 2; i++)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await sender.Send(new GetName(1), Token));
            Assert.Contains("root service provider", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal("name 1", (await provider.Send(new GetName(1), Token)).Response);
    }

    [Fact]
    public async Task A_singleton_handler_behind_a_scoped_behavior_needs_a_scope()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await provider.GetRequiredService<ISender>().Send(new CountNames(), Token));
    }

    [Fact]
    public async Task One_service_collection_can_be_built_twice()
    {
        var services = new ServiceCollection().AddScoped<Trace>().AddMediator(m => m.AddModule<TestModule>());
        await using var first = services.BuildServiceProvider();
        await using var second = services.BuildServiceProvider();
        Assert.Equal("plain", await first.GetRequiredService<ISender>().Send(new Plain(), Token));
        await first.DisposeAsync();
        Assert.Equal("plain", await second.GetRequiredService<ISender>().Send(new Plain(), Token));
    }

    [Fact]
    public async Task Scopes_do_not_share_handlers()
    {
        await using var provider = Application.Build();
        var traces = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => provider.Send(new GetName(i), Token), Token)));
        Assert.All(traces, static t => Assert.Equal("handler", t.Trace));
        Assert.Equal(Enumerable.Range(0, 200).Select(static i => $"name {i}"), traces.Select(static t => t.Response));
    }
}
