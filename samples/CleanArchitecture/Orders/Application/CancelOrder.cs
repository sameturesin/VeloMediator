using Microsoft.EntityFrameworkCore;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Orders.Application;

public sealed record CancelOrder(int Id) : IShopCommand<Unit>;

internal sealed class CancelOrderHandler(IOrdersDb db) : IRequestHandler<CancelOrder, Result<Unit>>
{
    public async ValueTask<Result<Unit>> Handle(CancelOrder request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return new Failure(FailureKind.NotFound, "order.unknown", "There is no such order.");
        }

        if (!order.Cancel())
        {
            return new Failure(FailureKind.Conflict, "order.cancelled", "The order was cancelled before.");
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
