using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.AI.Internal;

namespace VeloMediator.AI;

/// <summary>Offers the queries with an <see cref="AIToolAttribute"/> as tools for an AI model.</summary>
public static class MediatorToolExtensions
{
    /// <summary>Makes <see cref="GetMediatorTools"/> work. Call it next to <c>AddMediator</c>.</summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">Changes the settings, or null.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddMediatorTools(this IServiceCollection services, Action<AIToolOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new AIToolOptions();
        configure?.Invoke(options);

        // The catalog is a singleton, so the provider that it receives is the root one.
        return services.AddSingleton(provider => new ToolCatalog(provider.GetRequiredService<IServiceProvider>(), provider.GetRequiredService<IQueryCatalog>(), options));
    }

    /// <summary>
    /// The tools, for example for <see cref="ChatOptions.Tools"/>. Each call sends the query through all behaviors of the application, so
    /// the permissions of the current user count.
    /// </summary>
    /// <param name="services">
    /// The provider of a scope, such as <c>HttpContext.RequestServices</c>: the tools then run in this scope. From the root provider the
    /// tools run in the scope that comes with each call (<see cref="AIFunctionArguments.Services"/>), as in a server of the Model Context
    /// Protocol.
    /// </param>
    /// <returns>The tools, sorted by name.</returns>
    /// <exception cref="InvalidOperationException">A tool has no valid name, shares its name, or does not say who may use it.</exception>
    public static IReadOnlyList<AIFunction> GetMediatorTools(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<ToolCatalog>().ToolsFor(services);
    }
}
