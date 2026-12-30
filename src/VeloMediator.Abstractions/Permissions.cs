// The namespace is that of the package that had these types first. They live here, so that other packages can use them too.
namespace VeloMediator.Behaviors;

/// <summary>The answer of an <see cref="IPermissionChecker"/>.</summary>
public enum PermissionResult
{
    /// <summary>The caller does not have the permission.</summary>
    Denied = 0,

    /// <summary>Nobody is signed in.</summary>
    NotSignedIn = 1,

    /// <summary>The caller has the permission.</summary>
    Granted = 2,
}

/// <summary>Decides whether the current caller has a permission. The application implements it and registers it.</summary>
public interface IPermissionChecker
{
    /// <summary>Checks one permission.</summary>
    /// <param name="permission">The name from <see cref="RequirePermissionAttribute"/>.</param>
    /// <param name="request">The request, for rules that depend on its content.</param>
    /// <param name="cancellationToken">The token of the request.</param>
    /// <returns>The decision.</returns>
    ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken);
}
