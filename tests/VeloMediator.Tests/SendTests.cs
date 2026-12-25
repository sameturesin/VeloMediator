using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public sealed class SendTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_calls_the_internal_handler()
    {
        await using var provider = Application.Build();
        Assert.Equal(("name 3", "handler"), await provider.Send(new GetName(3), Token));
    }

    [Fact]
    public async Task Send_supports_value_type_nullable_and_struct_messages()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
        Assert.Equal((42, "log"), await provider.Send(new CountNames(), Token));
        Assert.Equal((null, "log"), await provider.Send(new GetOptionalName(1), Token));
        Assert.Equal((5, "log"), await provider.Send(new StructRequest(5), Token));
    }

    [Fact]
    public async Task Send_object_finds_the_handler_and_runs_the_behaviors()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
        await using var scope = provider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        Assert.Equal("name 1", await sender.Send((object)new GetName(1), Token));
        Assert.Equal(42, await sender.Send((object)new CountNames(), Token));
        Assert.Equal(5, await sender.Send((object)new StructRequest(5), Token));
        Assert.Equal("log > handler > log > log", scope.ServiceProvider.GetRequiredService<Trace>().ToString());
    }

    [Fact]
    public async Task Send_rejects_null_and_unknown_messages()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await sender.Send<string>(null!, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await sender.Send((object)null!, Token));
        var error = await Assert.ThrowsAsync<MediatorConfigurationException>(async () => await sender.Send(new object(), Token));
        Assert.Contains("System.Object", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_without_modules_explains_what_is_missing()
    {
        await using var provider = new ServiceCollection().AddMediator(_ => { }).BuildServiceProvider();
        var error = await Assert.ThrowsAsync<MediatorConfigurationException>(async () => await provider.GetRequiredService<ISender>().Send(new Plain(), Token));
        Assert.Contains("AddModule", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancellation_reaches_the_handler()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => provider.Send(new GetName(1), source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public async Task Stack_trace_of_a_handler_error_shows_application_code_only()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(CommandBehavior<,>)));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Send(new Rename(-1), Token));
        Assert.Contains("RenameHandler.Handle", error.StackTrace, StringComparison.Ordinal);
        Assert.Contains("LogBehavior", error.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("VeloMediator.Internal", error.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("RequestPipeline`2.Invoke", error.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("Node", error.StackTrace, StringComparison.Ordinal);
    }
}
