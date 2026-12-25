using Microsoft.Extensions.DependencyInjection;

namespace ModularSample.Orders;

public static class OrdersServices
{
    public static IServiceCollection AddOrders(this IServiceCollection services) => services.AddSingleton<OrderStore>().AddScoped<OrderJobs>();
}
