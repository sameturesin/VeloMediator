// A small MediatR 12 application. check-package.sh runs it, moves it with the tool, and runs it again: both must print the same.
using MediatR;
using MediatR.Pipeline;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddTransient(typeof(IPipelineBehavior<,>), typeof(Outer<,>));
services.AddMediatR(c =>
{
    c.RegisterServicesFromAssembly(typeof(PlaceOrder).Assembly);
    c.AddOpenBehavior(typeof(Inner<,>));
    c.AddOpenRequestPostProcessor(typeof(After<,>));
    c.AddOpenRequestPreProcessor(typeof(Before<>));
});
await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

Console.WriteLine(await mediator.Send(new PlaceOrder("keyboard")));
await mediator.Send(new CancelOrder(1));
IBaseRequest any = new PlaceOrder("mouse");
Console.WriteLine(await mediator.Send(any));
Console.WriteLine(string.Join(", ", await Task.WhenAll(mediator.Send(new PlaceOrder("pen")), mediator.Send(new PlaceOrder("ink")))));
await mediator.Publish(new OrderPlaced(4));
await foreach (var number in mediator.CreateStream(new Numbers(3)))
{
    Console.WriteLine(number);
}

public sealed record PlaceOrder(string Product) : IRequest<int>;
public sealed record CancelOrder(int Id) : IRequest;
public sealed record OrderPlaced(int Id) : INotification;
public sealed record Numbers(int Count) : IStreamRequest<int>;

internal sealed class PlaceOrderHandler : IRequestHandler<PlaceOrder, int>
{
    public Task<int> Handle(PlaceOrder request, CancellationToken cancellationToken) => Task.FromResult(request.Product.Length);
}

internal sealed class CancelOrderHandler : IRequestHandler<CancelOrder>
{
    public async Task Handle(CancelOrder request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (request.Id == 0)
        {
            return;
        }

        Console.WriteLine($"cancelled {request.Id}");
    }
}

internal sealed class Mail : INotificationHandler<OrderPlaced>
{
    public Task Handle(OrderPlaced notification, CancellationToken cancellationToken)
    {
        Console.WriteLine($"mail for {notification.Id}");
        return Task.CompletedTask;
    }
}

internal sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
{
    public async IAsyncEnumerable<int> Handle(Numbers request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 1; i <= request.Count; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }
}

internal sealed class Outer<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        Console.WriteLine($"outer {typeof(TRequest).Name}");
        return await next();
    }
}

internal sealed class Inner<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        Console.WriteLine("inner");
        var response = await next();
        Console.WriteLine("inner is done");
        return response;
    }
}

internal sealed class Before<TRequest> : IRequestPreProcessor<TRequest>
    where TRequest : notnull
{
    public Task Process(TRequest request, CancellationToken cancellationToken)
    {
        Console.WriteLine("before");
        return Task.CompletedTask;
    }
}

internal sealed class After<TRequest, TResponse> : IRequestPostProcessor<TRequest, TResponse>
    where TRequest : notnull
{
    public Task Process(TRequest request, TResponse response, CancellationToken cancellationToken)
    {
        Console.WriteLine("after");
        return Task.CompletedTask;
    }
}
