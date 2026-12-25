using Microsoft.EntityFrameworkCore;
using VeloMediator;

namespace Shop.Orders.Application;

/// <summary>All orders, row by row. The list never has to be in memory as a whole.</summary>
public sealed record ExportOrders : IStreamQuery<OrderDto>;

internal sealed class ExportOrdersHandler(IOrdersDb db) : IStreamQueryHandler<ExportOrders, OrderDto>
{
    public IAsyncEnumerable<OrderDto> Handle(ExportOrders query, CancellationToken cancellationToken)
        => db.Orders.AsNoTracking().OrderBy(o => o.Id).Select(o => new OrderDto(o.Id, o.Product, o.Count, o.Total, o.IsCancelled)).AsAsyncEnumerable();
}
