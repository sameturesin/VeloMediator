// The namespace is that of the package that had this interface first. It lives here, so that other packages can use it too.
namespace VeloMediator.Behaviors;

/// <summary>
/// Who runs the current request. The application implements it, usually from <c>HttpContext.User</c>, and registers it as scoped.
/// Caching, auditing and idempotency use it.
/// </summary>
public interface IRequestUser
{
    /// <summary>A permanent identifier of the user, or null when nobody is signed in.</summary>
    string? UserId { get; }

    /// <summary>The group of the user, for example a department or a tenant, or null when there is none.</summary>
    string? GroupId { get; }
}

/// <summary>
/// An <see cref="IRequestUser"/> that can also stand for somebody who is not here any more. A stored message remembers who caused it, and
/// before its handlers run, this service gets that user. Without it, the handlers have no user.
/// </summary>
/// <remarks>Only the identifiers are stored, never the permissions: those may have changed until the delivery.</remarks>
public interface IRestorableRequestUser : IRequestUser
{
    /// <summary>From now on, this service returns these identifiers. Called once, at the start of a new scope.</summary>
    /// <param name="userId">The user, or null when nobody was signed in.</param>
    /// <param name="groupId">The group, or null when there was none.</param>
    void Restore(string? userId, string? groupId);
}
