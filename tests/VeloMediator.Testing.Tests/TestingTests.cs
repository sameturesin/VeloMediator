using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Testing.Tests;

[MediatorModule]
public sealed partial class ShopModule;

public sealed record GetPrice(string Product) : IQuery<decimal>;

public sealed record PlaceOrder(string Product) : ICommand<Unit>;

public sealed record OrderPlaced(string Product) : INotification;

public sealed record ListProducts : IStreamQuery<string>;

public interface IPrices
{
    decimal Find(string product);
}

internal sealed class GetPriceHandler(IPrices prices) : IRequestHandler<GetPrice, decimal>
{
    public ValueTask<decimal> Handle(GetPrice request, CancellationToken cancellationToken) => new(prices.Find(request.Product));
}

internal sealed class PlaceOrderHandler(IPublisher publisher) : IRequestHandler<PlaceOrder, Unit>
{
    public async ValueTask<Unit> Handle(PlaceOrder request, CancellationToken cancellationToken)
    {
        await publisher.Publish(new OrderPlaced(request.Product), cancellationToken);
        return default;
    }
}

internal sealed class ListProductsHandler : IStreamQueryHandler<ListProducts, string>
{
    public IAsyncEnumerable<string> Handle(ListProducts query, CancellationToken cancellationToken) => Enumerable.Range(0, 2).Select(static i => i == 0 ? "a" : "b").ToAsyncEnumerable();
}

public sealed class Counter
{
    public int Value { get; set; }
}

internal sealed class CountOrders(Counter counter) : INotificationHandler<OrderPlaced>
{
    public ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken)
    {
        counter.Value++;
        return default;
    }
}

public sealed class TestingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_fake_answers_and_remembers()
    {
        var mediator = new FakeMediator();
        mediator.Setup((GetPrice query) => query.Product.Length * 1m)
            .SetupStream((ListProducts _) => Enumerable.Repeat("x", 2));
        Assert.Equal(3m, await mediator.Send(new GetPrice("pen"), Token));
        Assert.Equal(4m, await mediator.Send((object)new GetPrice("book"), Token));
        Assert.Equal(["x", "x"], await mediator.Stream(new ListProducts(), Token).ToListAsync(Token));
        await mediator.Publish(new OrderPlaced("pen"), Token);
        Assert.Equal(["pen", "book"], mediator.Sent<GetPrice>().Select(static q => q.Product));
        Assert.Equal("book", mediator.ShouldHaveSent<GetPrice>(static q => q.Product == "book").Product);
        Assert.Equal("pen", mediator.ShouldHavePublished<OrderPlaced>().Product);
        mediator.ShouldNotHaveSent<PlaceOrder>();
        mediator.ShouldNotHavePublished<OrderPlaced>(static n => n.Product == "book");
        Assert.Equal(4, mediator.Messages.Count);
    }

    [Fact]
    public async Task A_fake_can_answer_asynchronously_or_throw()
    {
        var mediator = new FakeMediator().Setup<GetPrice, decimal>(static async (_, ct) =>
        {
            await Task.Delay(1, ct);
            return 5m;
        });
        Assert.Equal(5m, await mediator.Send(new GetPrice(""), Token));
        mediator.Setup<GetPrice, decimal>(static _ => throw new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(async () => await mediator.Send(new GetPrice(""), Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await mediator.Send(new GetPrice(""), new CancellationToken(true)));
    }

    [Fact]
    public async Task A_fake_needs_no_answer_for_a_command_without_a_response_and_explains_the_others()
    {
        var mediator = new FakeMediator();
        await mediator.Send(new PlaceOrder("pen"), Token);
        Assert.Equal(Unit.Value, await mediator.Send((object)new PlaceOrder("pen"), Token));
        Assert.Contains("mediator.Setup((GetPrice message)", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.Send(new GetPrice(""), Token))).Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.Send((object)new GetPrice(""), Token));
        Assert.Contains("SetupStream", Assert.Throws<InvalidOperationException>(() => mediator.Stream(new ListProducts(), Token)).Message, StringComparison.Ordinal);
#pragma warning disable VMED021 // The run time check is tested here.
        await Assert.ThrowsAsync<ArgumentException>(async () => await mediator.Publish("text", Token));
#pragma warning restore VMED021
    }

    [Fact]
    public async Task A_failed_expectation_says_what_happened()
    {
        var mediator = new FakeMediator();
        Assert.Equal("Expected PlaceOrder to be sent. Sent: nothing.", Assert.Throws<MessageAssertionException>(() => mediator.ShouldHaveSent<PlaceOrder>()).Message);
        await mediator.Send(new PlaceOrder("pen"), Token);
        Assert.Equal(
            "Expected a match for PlaceOrder to be sent. Sent: PlaceOrder { Product = pen }.",
            Assert.Throws<MessageAssertionException>(() => mediator.ShouldHaveSent<PlaceOrder>(static o => o.Product == "book")).Message);
        Assert.StartsWith("Did not expect PlaceOrder", Assert.Throws<MessageAssertionException>(() => mediator.ShouldNotHaveSent<PlaceOrder>()).Message, StringComparison.Ordinal);
        Assert.Throws<MessageAssertionException>(() => mediator.ShouldHavePublished<OrderPlaced>());
        await mediator.Publish((object)new OrderPlaced("pen"), Token);
        Assert.Throws<MessageAssertionException>(() => mediator.ShouldNotHavePublished<OrderPlaced>());
    }

    [Fact]
    public async Task A_recorder_sees_what_handlers_publish_and_the_pipeline_still_runs()
    {
        // GetPriceHandler needs IPrices, which is missing on purpose: only the handler under test is created.
        var services = new ServiceCollection().AddSingleton<Counter>().AddMediator(static m => m.AddModule<ShopModule>()).RecordMessages();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await provider.SendInScope(new PlaceOrder("pen"), Token);
        await provider.PublishInScope(new OrderPlaced("book"), Token);
        Assert.Equal(["a", "b"], await provider.StreamInScope(new ListProducts(), Token));
        var recorder = provider.GetRequiredService<MessageRecorder>();
        recorder.ShouldHaveSent<PlaceOrder>();
        Assert.Equal(["pen", "book"], recorder.Published<OrderPlaced>().Select(static o => o.Product));
        Assert.Equal(2, provider.GetRequiredService<Counter>().Value);
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMediator>().Send((object)new PlaceOrder("pen"), Token);
        await scope.ServiceProvider.GetRequiredService<IMediator>().Publish((object)new OrderPlaced("pen"), Token);
        Assert.Equal(7, recorder.Messages.Count);
    }

    [Fact]
    public void Recording_needs_a_mediator() => Assert.Throws<InvalidOperationException>(() => new ServiceCollection().RecordMessages());
}
