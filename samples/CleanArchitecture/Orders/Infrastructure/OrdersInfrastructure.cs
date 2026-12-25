using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Orders.Application;
using Shop.Orders.Domain;
using VeloMediator.EntityFrameworkCore;

namespace Shop.Orders.Infrastructure;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options), IOrdersDb
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Order>().Property(o => o.Product).HasMaxLength(100);
    }
}

public static class OrdersInfrastructure
{
    /// <summary>SQLite keeps the sample free of setup. A real application uses the database that it runs on in production.</summary>
    public static IServiceCollection AddOrders(this IServiceCollection services, string connectionString)
        => services.AddDbContext<OrdersDbContext>(o => o.UseSqlite(connectionString))
            .AddScoped<IOrdersDb>(p => p.GetRequiredService<OrdersDbContext>())
            .AddMediatorDatabase<OrdersDbContext>(o => o.RunWorker = false); // no outbox here; samples/OutboxSample has one
}
