using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Internal;

namespace VeloMediator;

/// <summary>Adds the mediator to a service collection.</summary>
public static class MediatorServiceCollectionExtensions
{
    /// <summary>Adds <see cref="ISender"/>, the handlers of the given modules and the pipeline behaviors.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Adds modules and behaviors. The order of the behaviors is the order in which they run.</param>
    /// <returns><paramref name="services"/>.</returns>
    /// <exception cref="MediatorConfigurationException">The mediator was already added, or a module or behavior is not valid.</exception>
    public static IServiceCollection AddMediator(this IServiceCollection services, Action<MediatorBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType == typeof(DispatchTable))
            {
                throw new MediatorConfigurationException("AddMediator was already called for this service collection. Add all modules and behaviors in one call.");
            }
        }

        var builder = new MediatorBuilder(services);
        configure(builder);
        builder.Complete();

        // The table is a singleton, so the provider that it receives is the root one.
        services.AddSingleton(provider => new DispatchTable(provider.GetRequiredService<IServiceProvider>(), builder));

        // Transient: it only holds the provider of the scope that it was resolved from (ADR 0005). Registered by type, not by
        // factory, so that the container compiles the constructor call with the table as a constant.
        services.AddTransient<ISender, Mediator>();
        return services;
    }
}
