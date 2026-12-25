using System.Runtime.CompilerServices;
using ModularSample.Kernel;
using VeloMediator;

namespace ModularSample.Catalog;

[MediatorModule]
public sealed partial class CatalogModule;

public sealed record GetPrice(string Product) : IQuery<Result<decimal>>;

/// <summary>Reads the price list item by item. A real one could be too long for the memory.</summary>
public sealed record ListPrices : IStreamQuery<PricedProduct>;

public sealed record PricedProduct(string Product, decimal Price);

/// <summary>What other modules may use directly.</summary>
public sealed class PriceList
{
    private readonly Dictionary<string, decimal> _prices = new() { ["keyboard"] = 40m, ["mouse"] = 15m };

    public decimal? Find(string product) => _prices.TryGetValue(product, out var price) ? price : null;

    internal IEnumerable<PricedProduct> All => _prices.Select(static p => new PricedProduct(p.Key, p.Value));
}

internal sealed class GetPriceHandler(PriceList prices) : IRequestHandler<GetPrice, Result<decimal>>
{
    public ValueTask<Result<decimal>> Handle(GetPrice request, CancellationToken cancellationToken)
        => new(prices.Find(request.Product) ?? 0m);
}

internal sealed class ListPricesHandler(PriceList prices) : IStreamQueryHandler<ListPrices, PricedProduct>
{
    public async IAsyncEnumerable<PricedProduct> Handle(ListPrices query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var product in prices.All)
        {
            await Task.Yield(); // a database would be asked here
            cancellationToken.ThrowIfCancellationRequested();
            yield return product;
        }
    }
}
