// The namespace is that of the package that had these types first. They live here, so that other packages can use them too.
namespace VeloMediator.Behaviors;

/// <summary>How a command ended.</summary>
public enum AuditOutcome
{
    /// <summary>The command succeeded.</summary>
    Succeeded = 0,

    /// <summary>The command was refused or failed. <see cref="AuditEntry.Reason"/> says why.</summary>
    Failed = 1,

    /// <summary>The caller canceled the command.</summary>
    Canceled = 2,
}

/// <summary>Who ran which command, when, and how it ended. It never contains the content of the command.</summary>
/// <param name="Command">The full name of the command type.</param>
/// <param name="UserId">The user, or null when nobody was signed in.</param>
/// <param name="GroupId">The group of the user, or null.</param>
/// <param name="StartedAt">When the command started, in UTC.</param>
/// <param name="Duration">How long it took.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Reason">The code of the failure or the type name of the exception, or null.</param>
/// <param name="TraceId">The trace that the command belongs to, or null.</param>
public sealed record AuditEntry(
    string Command, string? UserId, string? GroupId, DateTimeOffset StartedAt, TimeSpan Duration, AuditOutcome Outcome, string? Reason, string? TraceId);

/// <summary>Stores audit entries. The application implements it and registers it.</summary>
public interface IAuditWriter
{
    /// <summary>
    /// Stores one entry. Use a connection of its own: the <c>DbContext</c> of the command may hold changes that must not be saved.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">Never canceled by the caller of the command, so that nobody can avoid the entry.</param>
    /// <returns>A task that ends when the entry is stored.</returns>
    ValueTask Write(AuditEntry entry, CancellationToken cancellationToken);
}
