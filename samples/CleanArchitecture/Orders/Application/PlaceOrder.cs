using FluentValidation;
using Shop.Catalog;
using Shop.Orders.Contracts;
using Shop.Orders.Domain;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Orders.Application;

public sealed record PlaceOrder(string Product, int Count) : IShopCommand<int>;

internal sealed class PlaceOrderValidator : AbstractValidator<PlaceOrder>
{
    public PlaceOrderValidator()
    {
        RuleFor(static o => o.Product).NotEmpty().WithErrorCode("required").WithMessage("Choose a product.");
        RuleFor(static o => o.Count).InclusiveBetween(1, 100).WithErrorCode("range").WithMessage("Order between 1 and 100 pieces.");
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
        await db.SaveChangesAsync(cancellationToken); // needed here only because the database chooses the number of the order
        await publisher.Publish(new OrderPlaced(order.Id, order.Product, order.Count), cancellationToken);
        return order.Id;
    }
}
