using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using VeloMediator;

namespace Shop.Orders.Application;

/// <summary>New orders as they come in. It never ends by itself; the reader stops.</summary>
/// <param name="AfterId">The last order that the reader has seen, or null to start now.</param>
public sealed record WatchOrders(int? AfterId) : IStreamQuery<OrderDto>;

internal sealed class WatchOrdersHandler(IOrdersDb db) : IStreamQueryHandler<WatchOrders, OrderDto>
{
    public async IAsyncEnumerable<OrderDto> Handle(WatchOrders query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var last = query.AfterId ?? await db.Orders.MaxAsync(static o => (int?)o.Id, cancellationToken) ?? 0;
        while (true)
        {
            // Asking the database also finds orders of other servers, and those that came in while the reader was away.
            var orders = await db.Orders.AsNoTracking().Where(o => o.Id > last).OrderBy(o => o.Id)
                .Select(o => new OrderDto(o.Id, o.Product, o.Count, o.Total, o.IsCancelled)).Take(100).ToListAsync(cancellationToken);
            foreach (var order in orders)
            {
                yield return order;
                last = order.Id;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}
