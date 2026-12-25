using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Shop.Orders.Contracts;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Catalog;

// A small module needs no layers: one project, and everything that others do not need is internal.
[MediatorModule]
public sealed partial class CatalogModule;

/// <summary>The same for everyone, so all users share the cached response.</summary>
[Cached(CacheScope.Everyone, ExpirationSeconds = 300, Tags = [ProductStore.CacheTag])]
public sealed record GetProduct(string Name) : IShopQuery<ProductDto>, ICacheKey
{
    public string CacheKey => Name;
}

public sealed record ProductDto(string Name, decimal Price, int Stock);

/// <summary>What other modules may ask directly. A handler does not send requests to other handlers.</summary>
public interface IProductPrices
{
    ValueTask<decimal?> Find(string product, CancellationToken cancellationToken);
}

/// <summary>Published by the catalog itself, so it can stay internal.</summary>
[NotificationStrategy(PublishStrategy.Background)]
internal sealed record StockIsLow(string Product) : INotification;

internal sealed class ProductStore : IProductPrices
{
    public const string CacheTag = "products";

    public ConcurrentDictionary<string, ProductDto> Products { get; } = new()
    {
        ["keyboard"] = new("keyboard", 40m, 10),
        ["mouse"] = new("mouse", 15m, 3),
    };

    public ConcurrentQueue<string> ToOrder { get; } = [];

    public ValueTask<decimal?> Find(string product, CancellationToken cancellationToken) => new(Products.TryGetValue(product, out var found) ? found.Price : null);
}

internal sealed class GetProductHandler(ProductStore store) : IRequestHandler<GetProduct, Result<ProductDto>>
{
    public ValueTask<Result<ProductDto>> Handle(GetProduct request, CancellationToken cancellationToken)
        => new(store.Products.TryGetValue(request.Name, out var product) ? product : new Failure(FailureKind.NotFound, "product.unknown", "There is no such product."));
}

/// <summary>Takes ordered pieces out of the stock. The orders module does not know this class.</summary>
internal sealed class TakeFromStock(ProductStore store, IPublisher publisher, HybridCache cache) : INotificationHandler<OrderPlaced>
{
    public async ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken)
    {
        var left = store.Products.AddOrUpdate(notification.Product, static name => new(name, 0m, 0), (_, old) => old with { Stock = old.Stock - notification.Count });
        // A command would use [InvalidatesCache]. Here the change is made by a notification handler.
        await cache.RemoveByTagAsync(ProductStore.CacheTag, cancellationToken);
        if (left.Stock < 3)
        {
            await publisher.Publish(new StockIsLow(notification.Product), cancellationToken);
        }
    }
}

internal sealed class NoteLowStock(ProductStore store) : INotificationHandler<StockIsLow>
{
    public ValueTask Handle(StockIsLow notification, CancellationToken cancellationToken)
    {
        store.ToOrder.Enqueue(notification.Product);
        return default;
    }
}

public static class CatalogServices
{
    public static IServiceCollection AddCatalog(this IServiceCollection services)
        => services.AddSingleton<ProductStore>().AddSingleton<IProductPrices>(static p => p.GetRequiredService<ProductStore>());
}
