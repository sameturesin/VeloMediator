using VeloMediator;

namespace CoreSample;

[MediatorModule]
public sealed partial class OrdersModule;

public sealed record Order(int Id, string Product);

public sealed record PlaceOrder(string Product) : ICommand<int>;

public sealed record GetOrder(int Id) : IQuery<Order?>;

public sealed record CountOrders : IQuery<int>;

internal sealed class OrderStore
{
    public List<Order> Orders { get; } = [];
}

internal sealed class PlaceOrderHandler(OrderStore store) : IRequestHandler<PlaceOrder, int>
{
    public ValueTask<int> Handle(PlaceOrder request, CancellationToken cancellationToken)
    {
        var order = new Order(store.Orders.Count + 1, request.Product);
        store.Orders.Add(order);
        return new(order.Id);
    }
}

internal sealed class GetOrderHandler(OrderStore store) : IRequestHandler<GetOrder, Order?>
{
    public ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken) => new(store.Orders.Find(o => o.Id == request.Id));
}

internal sealed class CountOrdersHandler(OrderStore store) : IRequestHandler<CountOrders, int>
{
    public ValueTask<int> Handle(CountOrders request, CancellationToken cancellationToken) => new(store.Orders.Count);
}
