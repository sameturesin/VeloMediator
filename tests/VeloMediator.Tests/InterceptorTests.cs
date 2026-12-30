using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public record BaseMessage : IRequest<string>;

public sealed record DerivedMessage : BaseMessage;

internal sealed class BaseOrDerivedHandler : IRequestHandler<BaseMessage, string>, IRequestHandler<DerivedMessage, string>
{
    public ValueTask<string> Handle(BaseMessage request, CancellationToken cancellationToken) => new("base");

    public ValueTask<string> Handle(DerivedMessage request, CancellationToken cancellationToken) => new("derived");
}

/// <summary>Runs with and without interceptors. A fake sender must receive the call in both cases.</summary>
public sealed class InterceptorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Calls_are_intercepted_only_on_request()
    {
#if INTERCEPTED
        const bool Expected = true;
#else
        const bool Expected = false;
#endif
        Assert.Equal(Expected, typeof(InterceptorTests).Assembly.GetTypes().Any(static t => t.Name.EndsWith("Interceptors", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_fake_receives_the_calls()
    {
        var fake = new Fake();
        Assert.Equal("fake", await ((ISender)fake).Send(new Plain(), Token));
        Assert.Equal(-1, await ((IMediator)fake).Send(new StructRequest(1), Token));
        await ((IPublisher)fake).Publish(new Ping(), Token);
        await ((IMediator)fake).Publish(new StockChanged(1), Token);
        Assert.Equal(4, fake.Calls);
    }

    [Fact]
    public async Task Null_is_refused_as_usual()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        Assert.Equal("request", (await Assert.ThrowsAsync<ArgumentNullException>(async () => await mediator.Send((Plain)null!, Token))).ParamName);
        Assert.Equal("notification", (await Assert.ThrowsAsync<ArgumentNullException>(async () => await mediator.Publish((Ping)null!, Token))).ParamName);
    }

    [Fact]
    public async Task A_message_without_a_handler_behaves_as_usual()
    {
        await using var provider = new ServiceCollection().AddMediator(static _ => { }).BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();
        await Assert.ThrowsAsync<MediatorConfigurationException>(async () => await mediator.Send(new Plain(), Token));
        await mediator.Publish(new Ping(), Token);
    }

    [Fact]
    public async Task A_derived_message_goes_to_its_own_handler()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        BaseMessage plain = new(), derived = new DerivedMessage();
        Assert.Equal("base", await mediator.Send(plain, Token));
        Assert.Equal("derived", await mediator.Send(derived, Token));
    }

    [Fact]
    public async Task A_message_of_unknown_type_goes_to_its_handler()
    {
        await using var provider = Application.Build();
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        IRequest<string> request = new DerivedMessage();
        Assert.Equal("derived", await mediator.Send(request, Token));
        Assert.Equal("base", await SendGeneric(mediator, new BaseMessage()));
        Assert.Equal(await mediator.Send(new StructRequest(20), Token), await SendGeneric(mediator, new StructRequest(20)));
        await PublishGeneric<INotification>(mediator, new NobodyListens());
        await PublishGeneric(mediator, new NobodyListens());
        Assert.Equal(["derived", "derived"], await SendConstrained(mediator));
    }

    [Fact]
    public async Task Errors_do_not_depend_on_what_the_compiler_knows()
    {
        await using var provider = new ServiceCollection().AddMediator(static _ => { }).BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();
        await Assert.ThrowsAsync<MediatorConfigurationException>(async () => await SendGeneric(mediator, new Plain()));
        Assert.Equal("request", (await Assert.ThrowsAsync<ArgumentNullException>(async () => await SendGeneric<string>(mediator, null!))).ParamName);
        Assert.Equal("notification", (await Assert.ThrowsAsync<ArgumentNullException>(async () => await PublishGeneric<INotification>(mediator, null!))).ParamName);
    }

    [Fact]
    public async Task A_fake_receives_messages_of_unknown_type()
    {
        var fake = new Fake();
        Assert.Equal("fake", await SendGeneric(fake, new Plain()));
        await PublishGeneric<INotification>(fake, new Ping());
        await PublishGeneric(fake, new StockChanged(1));
        Assert.Equal(3, fake.Calls);
    }

    private static ValueTask<T> SendGeneric<T>(IMediator mediator, IRequest<T> request) => mediator.Send(request, Token);

    private static async Task<string[]> SendConstrained<TSender>(TSender sender)
        where TSender : ISender
    {
        IRequest<string> unknown = new DerivedMessage();
        return [await sender.Send(unknown, Token), await sender.Send(new DerivedMessage(), Token)];
    }

    private static ValueTask PublishGeneric<T>(IMediator mediator, T notification)
        where T : INotification => mediator.Publish(notification, Token);

    private sealed record NobodyListens : INotification;

    [Fact]
    public void An_expression_tree_keeps_the_original_call()
    {
        Expression<Func<ISender, ValueTask<string>>> send = static s => s.Send(new Plain(), default);
        Assert.Equal(typeof(ISender), ((MethodCallExpression)send.Body).Method.DeclaringType);
    }

    private sealed class Fake : IMediator
    {
        public int Calls { get; private set; }

        public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            Calls++;
            return new((TResponse)(object)(request is Plain ? "fake" : -1));
        }

        public ValueTask<object?> Send(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            Calls++;
            return default;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
