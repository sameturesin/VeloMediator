using Microsoft.EntityFrameworkCore;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Orders.Application;

public sealed record GetOrder(int Id) : IShopQuery<OrderDto>;

public sealed record OrderDto(int Id, string Product, int Count, decimal Total, bool IsCancelled);

internal sealed class GetOrderHandler(IOrdersDb db) : IRequestHandler<GetOrder, Result<OrderDto>>
{
    public async ValueTask<Result<OrderDto>> Handle(GetOrder request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == request.Id)
            .Select(o => new OrderDto(o.Id, o.Product, o.Count, o.Total, o.IsCancelled))
            .SingleOrDefaultAsync(cancellationToken);
        return order is null ? new Failure(FailureKind.NotFound, "order.unknown", "There is no such order.") : order;
    }
}
