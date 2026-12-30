// The namespace is that of IPermissionChecker, so that an application finds both in one place.
namespace VeloMediator.Behaviors;

/// <summary>
/// Knows which features are switched on. The application implements it, for example with its configuration or with a feature management
/// library, and registers it.
/// </summary>
public interface IFeatureSwitches
{
    /// <summary>Is this feature on for the current caller?</summary>
    /// <param name="feature">The name from <see cref="RequireFeatureAttribute"/>.</param>
    /// <param name="cancellationToken">The token of the request.</param>
    /// <returns>True when the request may run.</returns>
    ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken);
}
