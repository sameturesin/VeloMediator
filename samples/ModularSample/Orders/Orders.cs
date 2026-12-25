using ModularSample.Catalog;
using ModularSample.Kernel;
using VeloMediator;

namespace ModularSample.Orders;

[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
[ModuleBehavior(typeof(ValidationBehavior<,>))]
public sealed partial class OrdersModule;

/// <summary>Orders a product. Because the record is partial, its documentation in the editor also names the handler.</summary>
public sealed partial record PlaceOrder(string Product, int Count) : ICommand<Result<int>>, IValidated, IAudited
{
    public string? Problem => Count > 0 ? null : "Order at least one.";
}

/// <summary>Other modules listen to this without knowing how orders work.</summary>
public sealed record OrderPlaced(int OrderId, decimal Total) : INotification;

internal sealed class OrderStore
{
    public Dictionary<int, decimal> Totals { get; } = [];
}

internal sealed class PlaceOrderHandler(OrderStore store, PriceList prices, IPublisher publisher) : IRequestHandler<PlaceOrder, Result<int>>
{
    public async ValueTask<Result<int>> Handle(PlaceOrder request, CancellationToken cancellationToken)
    {
        var id = store.Totals.Count + 1;
        store.Totals[id] = request.Count * (prices.Find(request.Product) ?? 0m);
        await publisher.Publish(new OrderPlaced(id, store.Totals[id]), cancellationToken);
        return id;
    }
}

// Internal to the module: the application cannot name it, and its behaviors still run.
internal sealed record CloseDay : ICommand<Result<decimal>>, IAudited;

internal sealed class CloseDayHandler(OrderStore store) : IRequestHandler<CloseDay, Result<decimal>>
{
    public ValueTask<Result<decimal>> Handle(CloseDay request, CancellationToken cancellationToken) => new(store.Totals.Values.Sum());
}

/// <summary>The door to the module for code that is not a request, such as a timer.</summary>
public sealed class OrderJobs(ISender sender)
{
    public async Task<decimal> CloseDay(CancellationToken cancellationToken) => (await sender.Send(new CloseDay(), cancellationToken)).Value;
}
