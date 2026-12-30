using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors;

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
    private static readonly string Name = RequestName<TRequest>.Full;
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
