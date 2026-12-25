namespace VeloMediator;

/// <summary>Why a request failed. A behavior passes it to <see cref="RequestPipeline{TRequest,TResponse}.Fail"/>.</summary>
/// <param name="Kind">The kind of failure, for example to choose an HTTP status code.</param>
/// <param name="Code">A stable code for programs, for example <c>orders.not-found</c>.</param>
/// <param name="Message">A text for people.</param>
/// <param name="Details">The single problems, for example one for each invalid property.</param>
public sealed record Failure(FailureKind Kind, string Code, string Message, IReadOnlyList<FailureDetail>? Details = null);

/// <summary>One problem of a <see cref="Failure"/>.</summary>
/// <param name="Member">The property it belongs to, or null.</param>
/// <param name="Code">A stable code for programs.</param>
/// <param name="Message">A text for people.</param>
public sealed record FailureDetail(string? Member, string Code, string Message);

/// <summary>Kinds of failure.</summary>
public enum FailureKind
{
    /// <summary>Something unexpected went wrong.</summary>
    Unexpected = 0,

    /// <summary>The request is not valid.</summary>
    Validation = 1,

    /// <summary>The caller is not signed in.</summary>
    Unauthorized = 2,

    /// <summary>The caller is not allowed to do this.</summary>
    Forbidden = 3,

    /// <summary>The thing that was asked for does not exist.</summary>
    NotFound = 4,

    /// <summary>The request contradicts the current state.</summary>
    Conflict = 5,

    /// <summary>Something that is needed does not respond. Trying again may help.</summary>
    Unavailable = 6,
}

/// <summary>
/// Implement it on your own result type, so that a behavior can answer with a failure instead of throwing.
/// </summary>
/// <typeparam name="TSelf">The type that implements the interface.</typeparam>
public interface IFailureResult<TSelf>
    where TSelf : IFailureResult<TSelf>
{
    /// <summary>Creates a failed result.</summary>
    /// <param name="failure">Why the request failed.</param>
    /// <returns>The failed result.</returns>
    static abstract TSelf FromFailure(Failure failure);
}

/// <summary>A behavior failed a request whose response type does not implement <see cref="IFailureResult{TSelf}"/>.</summary>
public class RequestFailedException : Exception
{
    private static readonly Failure Unknown = new(FailureKind.Unexpected, "unexpected", "The request failed.");

    /// <summary>Creates the exception.</summary>
    public RequestFailedException()
        : this(Unknown)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    public RequestFailedException(string message)
        : base(message) => Failure = Unknown;

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public RequestFailedException(string message, Exception innerException)
        : base(message, innerException) => Failure = Unknown;

    /// <summary>Creates the exception.</summary>
    /// <param name="failure">Why the request failed.</param>
    // Exceptions are logged, and the texts of a failure may repeat what a user typed. So only the kind and the code are in the message.
    public RequestFailedException(Failure failure)
        : base($"The request failed: {(failure ?? throw new ArgumentNullException(nameof(failure))).Kind}, {failure.Code}. See the Failure property.") => Failure = failure;

    /// <summary>Why the request failed.</summary>
    public Failure Failure { get; }
}
