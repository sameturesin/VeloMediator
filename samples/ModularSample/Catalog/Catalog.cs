using ModularSample.Kernel;
using VeloMediator;

namespace ModularSample.Catalog;

[MediatorModule]
public sealed partial class CatalogModule;

public sealed record GetPrice(string Product) : IQuery<Result<decimal>>;

/// <summary>What other modules may use directly.</summary>
public sealed class PriceList
{
    private readonly Dictionary<string, decimal> _prices = new() { ["keyboard"] = 40m, ["mouse"] = 15m };

    public decimal? Find(string product) => _prices.TryGetValue(product, out var price) ? price : null;
}

internal sealed class GetPriceHandler(PriceList prices) : IRequestHandler<GetPrice, Result<decimal>>
{
    public ValueTask<Result<decimal>> Handle(GetPrice request, CancellationToken cancellationToken)
        => new(prices.Find(request.Product) ?? 0m);
}
