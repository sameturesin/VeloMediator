using Shop.Catalog;
using Shop.Orders.Contracts;
using Shop.Orders.Domain;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Orders.Application;

public sealed partial record PlaceOrder(string Product, int Count) : IShopCommand<int>, IValidatable
{
    public IEnumerable<FailureDetail> Validate()
    {
        if (string.IsNullOrWhiteSpace(Product))
        {
            yield return new FailureDetail(nameof(Product), "required", "Choose a product.");
        }

        if (Count is < 1 or > 100)
        {
            yield return new FailureDetail(nameof(Count), "range", "Order between 1 and 100 pieces.");
        }
    }
}

internal sealed class PlaceOrderHandler(IOrdersDb db, IProductPrices prices, IPublisher publisher) : IRequestHandler<PlaceOrder, Result<int>>
{
    public async ValueTask<Result<int>> Handle(PlaceOrder request, CancellationToken cancellationToken)
    {
        if (await prices.Find(request.Product, cancellationToken) is not { } price)
        {
            return new Failure(FailureKind.NotFound, "product.unknown", "There is no such product.");
        }

        var order = Order.Place(request.Product, request.Count, price);
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.Publish(new OrderPlaced(order.Id, order.Product, order.Count), cancellationToken);
        return order.Id;
    }
}
