namespace VeloMediator.Behaviors;

/// <summary>
/// Who runs the current request. The application implements it, usually from <c>HttpContext.User</c>, and registers it as scoped.
/// Caching and auditing use it.
/// </summary>
public interface IRequestUser
{
    /// <summary>A permanent identifier of the user, or null when nobody is signed in.</summary>
    string? UserId { get; }

    /// <summary>The group of the user, for example a department or a tenant, or null when there is none.</summary>
    string? GroupId { get; }
}
