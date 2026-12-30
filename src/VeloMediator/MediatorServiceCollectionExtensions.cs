using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VeloMediator.Internal;

namespace VeloMediator;

/// <summary>Adds the mediator to a service collection.</summary>
public static class MediatorServiceCollectionExtensions
{
    /// <summary>Adds <see cref="IMediator"/>, <see cref="ISender"/> and <see cref="IPublisher"/>, the handlers of the given modules and the pipeline behaviors.</summary>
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

        Telemetry.Prepare();
        var builder = new MediatorBuilder(services);
        configure(builder);
        builder.Complete();

        // The table is a singleton, so the provider that it receives is the root one.
        services.AddSingleton(provider => new DispatchTable(provider.GetRequiredService<IServiceProvider>(), builder));

        services.AddSingleton<INotificationCatalog>(static provider => provider.GetRequiredService<DispatchTable>());
        services.AddSingleton<IQueryCatalog>(static provider => provider.GetRequiredService<DispatchTable>());

        // Transient: it only holds the provider of the scope that it was resolved from (ADR 0005). Registered by type, not by
        // factory, so that the container compiles the constructor call with the table as a constant.
        services.AddTransient<IMediator, Mediator>();
        services.AddTransient<ISender, Mediator>();
        services.AddTransient<IPublisher, Mediator>();

        // Only for applications that use it: an unused feature costs nothing.
        if (builder.UsesBackground)
        {
            services.AddSingleton(provider => new BackgroundQueue(provider.GetRequiredService<IServiceProvider>(), builder.BackgroundOptions, provider.GetService<ILoggerFactory>()));
            services.AddSingleton<IHostedService>(static provider => provider.GetRequiredService<BackgroundQueue>());
        }

        return services;
    }
}
