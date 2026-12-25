namespace VeloMediator.EntityFrameworkCore;

/// <summary>
/// The connection was lost during a commit, so nobody knows whether the changes were saved. The command is not repeated
/// automatically, because it could then run twice. An <see cref="IIdempotent"/> command can safely be sent again.
/// </summary>
public sealed class CommitOutcomeUnknownException : Exception
{
    private const string Text = "The connection was lost during the commit. The changes may have been saved or not.";

    /// <summary>Creates the exception.</summary>
    public CommitOutcomeUnknownException()
        : base(Text)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="innerException">The error of the database driver.</param>
    public CommitOutcomeUnknownException(Exception innerException)
        : base(Text, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public CommitOutcomeUnknownException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The error of the database driver.</param>
    public CommitOutcomeUnknownException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
