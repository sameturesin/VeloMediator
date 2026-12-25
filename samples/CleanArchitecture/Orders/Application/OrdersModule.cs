using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Orders.Domain;
using VeloMediator;

namespace Shop.Orders.Application;

[MediatorModule]
public sealed partial class OrdersModule;

/// <summary>What this layer needs besides its handlers.</summary>
public static class OrdersValidators
{
    public static IServiceCollection AddOrdersValidators(this IServiceCollection services)
        => services.AddSingleton<IValidator<PlaceOrder>, PlaceOrderValidator>();
}

/// <summary>What the use cases need from the database. Infrastructure implements it.</summary>
public interface IOrdersDb
{
    DbSet<Order> Orders { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
