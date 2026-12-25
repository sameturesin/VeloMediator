using System.Diagnostics;
using Microsoft.Extensions.Logging;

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

/// <summary>The log category of <see cref="AuditBehavior{TRequest,TResponse}"/>.</summary>
public sealed class AuditLog
{
    private AuditLog()
    {
    }
}

/// <summary>
/// Writes one <see cref="AuditEntry"/> for each command, also when it is refused. Add it before validation and authorization. When the
/// entry cannot be stored, an error with the whole entry is logged and the command keeps its result: it has already happened, and
/// reporting a failure would invite the caller to do it again.
/// </summary>
/// <typeparam name="TRequest">The type of the command.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="writer">Where the entries go.</param>
/// <param name="user">Who runs the command.</param>
/// <param name="logger">The logger.</param>
/// <param name="time">The clock. The default is the one of the system.</param>
public sealed partial class AuditBehavior<TRequest, TResponse>(IAuditWriter writer, IRequestUser user, ILogger<AuditLog> logger, TimeProvider? time = null) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    private static readonly string Name = typeof(TRequest).FullName ?? typeof(TRequest).Name;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        // Read now: a command such as "sign out" may change it.
        var (userId, groupId, startedAt, start) = (user.UserId, user.GroupId, _time.GetUtcNow(), _time.GetTimestamp());
        try
        {
            var response = await next.Invoke(request, cancellationToken).ConfigureAwait(false);
            var failure = Outcome.FailureOf(response);
            await Write(failure is null ? AuditOutcome.Succeeded : AuditOutcome.Failed, failure?.Code).ConfigureAwait(false);
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await Write(AuditOutcome.Canceled, null).ConfigureAwait(false);
            throw;
        }
        catch (Exception e)
        {
            await Write(AuditOutcome.Failed, e is RequestFailedException { Failure: var failure } ? failure.Code : e.GetType().FullName).ConfigureAwait(false);
            throw;
        }

        async ValueTask Write(AuditOutcome outcome, string? reason)
        {
            var entry = new AuditEntry(Name, userId, groupId, startedAt, _time.GetElapsedTime(start), outcome, reason, Activity.Current?.TraceId.ToHexString());
            try
            {
                await writer.Write(entry, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // See the summary of the class: the command has already happened.
            catch (Exception e)
#pragma warning restore CA1031
            {
                LogLost(logger, e, entry);
            }
        }
    }

    [LoggerMessage(1, LogLevel.Error, "An audit entry could not be stored: {Entry}")]
    private static partial void LogLost(ILogger logger, Exception exception, AuditEntry entry);
}
