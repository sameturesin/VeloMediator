using Microsoft.EntityFrameworkCore;
using Shop.Orders.Domain;
using VeloMediator;

namespace Shop.Orders.Application;

[MediatorModule]
public sealed partial class OrdersModule;

/// <summary>What the use cases need from the database. Infrastructure implements it.</summary>
public interface IOrdersDb
{
    DbSet<Order> Orders { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
