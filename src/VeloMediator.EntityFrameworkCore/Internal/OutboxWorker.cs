using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VeloMediator.Behaviors;
using VeloMediator.Internal;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>Delivers the messages of one outbox, and deletes old entries. Any number of processes may do this for the same database.</summary>
internal sealed partial class OutboxWorker(Database database, DatabaseCatalog catalog, INotificationCatalog notifications, MessageTypes types, IServiceProvider services, ILoggerFactory loggers) : BackgroundService
{
    private static readonly TimeSpan s_cleaningInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_measuringInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_waitForOthers = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan s_lastMoment = TimeSpan.FromSeconds(2);

    // The same name as in the core, so that an application names one source only.
    private static readonly ActivitySource s_source = new("VeloMediator", typeof(OutboxWorker).Assembly.GetName().Version?.ToString(3));

    private readonly ILogger _logger = loggers.CreateLogger("VeloMediator.Outbox");
    private readonly CancellationTokenSource _abort = new();
    private bool _hasToldAboutUser;

    private MediatorDatabaseOptions Options => database.Options;

    /// <summary>Takes no new messages, and gives those in progress as much time as the host allows.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        if (ExecuteTask is { IsCompleted: false } execution)
        {
            // The time is over. The handlers are canceled, and there is a moment to return their messages for the next server.
            await _abort.CancelAsync().ConfigureAwait(false);
            await execution.WaitAsync(s_lastMoment, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public override void Dispose()
    {
        _abort.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // the start of the application does not wait for the database
        var hasOutbox = await HasTable(typeof(OutboxEntry)).ConfigureAwait(false);
        var metrics = hasOutbox ? Measure(stoppingToken) : Task.CompletedTask;
        var running = new HashSet<Task>();
        var nextCleaning = 0L;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (Stopwatch.GetTimestamp() >= nextCleaning)
                {
                    nextCleaning = Stopwatch.GetTimestamp() + (long)(s_cleaningInterval.TotalSeconds * Stopwatch.Frequency);
                    await Clean(stoppingToken).ConfigureAwait(false);
                }

                running.RemoveWhere(static t => t.IsCompleted);
                var free = Options.Parallelism - running.Count;
                var claimed = hasOutbox && free > 0 ? await Claim(free, stoppingToken).ConfigureAwait(false) : [];
                foreach (var entry in claimed)
                {
                    running.Add(Task.Run(() => Deliver(entry), CancellationToken.None));
                }

                if (free == 0)
                {
                    await Task.WhenAny(running).WaitAsync(stoppingToken).ConfigureAwait(false);
                }
                else if (claimed.Count < free)
                {
                    await database.WakeUp.Wait(Options.PollingInterval, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The database may be away for a while. The worker must survive that.
            catch (Exception e)
#pragma warning restore CA1031
            {
                LogUnavailable(_logger, e, database.ContextType.Name);
                await Task.Delay(Options.PollingInterval, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        await Task.WhenAll([metrics, .. running]).ConfigureAwait(false);
    }

    /// <summary>
    /// Beside the deliveries, because the numbers matter most when every delivery hangs. The database is only asked while somebody listens.
    /// </summary>
    private async Task Measure(CancellationToken stoppingToken)
    {
        using var metrics = new OutboxMetrics(database.ContextType.Name);
        using var timer = new PeriodicTimer(s_measuringInterval);
        try
        {
            do
            {
                try
                {
                    metrics.Status = metrics.IsOn ? await InContext(OutboxStatus.Read, stoppingToken).ConfigureAwait(false) : null;
                }
#pragma warning disable CA1031 // The loop of the worker logs that the database is away. An old number would hide it.
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    metrics.Status = null;
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The application stops.
        }
    }

    /// <summary>See <see cref="MediatorDatabaseExtensions.DeliverOutboxAsync"/>.</summary>
    public static async Task<int> DeliverAll(IServiceProvider services, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        List<OutboxWorker> workers = [];
        try
        {
            foreach (var database in services.GetServices<Database>())
            {
                var worker = ActivatorUtilities.CreateInstance<OutboxWorker>(services, database);
                workers.Add(worker);
                if (!await worker.HasTable(typeof(OutboxEntry)).ConfigureAwait(false))
                {
                    workers.Remove(worker);
                    worker.Dispose();
                }
            }

            if (workers.Count == 0)
            {
                throw new InvalidOperationException("There is no outbox. Call services.AddMediatorDatabase<TContext>() and modelBuilder.AddMediatorTables().");
            }

            if (until?.ToUniversalTime() is { } limit)
            {
                // Once and not in the loop: a handler that schedules its own message again would never end. Only messages that were never
                // tried: the pause after an error stays.
                foreach (var worker in workers)
                {
                    await worker.InContext(
                        (c, ct) => c.Set<OutboxEntry>().Where(e => e.DueAt <= limit && e.DueAt > DateTimeOffset.UtcNow && e.LeaseId == null && e.Attempts == 0).ExecuteUpdateAsync(static s => s.SetProperty(static e => e.DueAt, DateTimeOffset.UnixEpoch), ct),
                        cancellationToken).ConfigureAwait(false);
                }
            }

            var delivered = 0;
            List<Exception> exceptions = [];
            bool again;
            do
            {
                // A handler may write to the outbox of another context, so one round without any work must go through all of them.
                again = false;
                foreach (var worker in workers)
                {
                    again |= await worker.DeliverDue(exceptions, () => delivered++, cancellationToken).ConfigureAwait(false);
                }
            }
            while (again);

            return exceptions.Count == 0 ? delivered : throw new AggregateException("Some outbox messages were not delivered.", exceptions);
        }
        finally
        {
            workers.ForEach(static w => w.Dispose());
        }
    }

    /// <summary>Returns true when there was anything to do or to wait for.</summary>
    private async Task<bool> DeliverDue(List<Exception> exceptions, Action delivered, CancellationToken cancellationToken)
    {
        using var stop = cancellationToken.Register(static w => ((OutboxWorker)w!)._abort.Cancel(), this);
        var worked = false;
        while (true)
        {
            if (await Claim(1, cancellationToken).ConfigureAwait(false) is [var entry])
            {
                if (await Deliver(entry, exceptions).ConfigureAwait(false))
                {
                    delivered();
                }

                cancellationToken.ThrowIfCancellationRequested();
                worked = true;
            }
            else if (await InContext(static (c, ct) => c.Set<OutboxEntry>().AnyAsync(static e => e.LeaseId != null && e.DueAt > DateTimeOffset.UtcNow, ct), cancellationToken).ConfigureAwait(false))
            {
                worked = true;
                await Task.Delay(s_waitForOthers, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                return worked;
            }
        }
    }

    private async Task<bool> HasTable(Type entity) => await InContext((c, _) => Task.FromResult(c.Model.FindEntityType(entity) is not null), CancellationToken.None).ConfigureAwait(false);

    /// <summary>Takes due messages and reserves them for the time of the lease. The transaction is short: no lock is held during the delivery.</summary>
    private Task<List<OutboxEntry>> Claim(int count, CancellationToken cancellationToken) => InContext(
        async (context, ct) =>
        {
            var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var entries = await Dialect.Of(context).LockDue(context, count, ct).ConfigureAwait(false);
                if (entries.Count == 0)
                {
                    return entries;
                }

                var ids = entries.ConvertAll(static e => e.Id);
                var lease = Guid.NewGuid();
                var seconds = Options.Lease.TotalSeconds;
                await context.Set<OutboxEntry>().Where(e => ids.Contains(e.Id)).ExecuteUpdateAsync(
                    s => s.SetProperty(static e => e.LeaseId, lease).SetProperty(static e => e.Attempts, static e => e.Attempts + 1).SetProperty(static e => e.DueAt, e => DateTimeOffset.UtcNow.AddSeconds(seconds)),
                    ct).ConfigureAwait(false);
                entries = await context.Set<OutboxEntry>().AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return entries;
            }
        },
        cancellationToken);

    /// <summary>Runs all handlers of a message that have not finished it yet, and writes down how it went. Never throws.</summary>
    /// <returns>True when all handlers have finished the message.</returns>
    private async Task<bool> Deliver(OutboxEntry entry, List<Exception>? exceptions = null)
    {
        try
        {
            // The handlers end before the lease does, so that no other server works on the message at the same time.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_abort.Token);
            limit.CancelAfter(Options.Lease * 0.9);
            var errors = await Run(entry, exceptions, limit.Token).ConfigureAwait(false);
            if (errors.Count == 0)
            {
                await Finish(entry, static s => s.SetProperty(static e => e.DeliveredAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.DueAt, (DateTimeOffset?)null)).ConfigureAwait(false);
                if (entry.OrderingKey is not null)
                {
                    database.WakeUp.Set(); // the next message with this key was not due before
                }

                return true;
            }

            if (_abort.IsCancellationRequested)
            {
                // The shutdown is not the fault of the message. Another server may continue at once.
                await Finish(entry, static s => s.SetProperty(static e => e.Attempts, static e => e.Attempts - 1).SetProperty(static e => e.DueAt, static e => DateTimeOffset.UtcNow)).ConfigureAwait(false);
            }
            else
            {
                await Fail(entry, string.Join(", ", errors.Distinct())).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // Nothing is lost: the message is delivered again after the lease.
        catch (Exception e)
#pragma warning restore CA1031
        {
            LogNotRecorded(_logger, e, entry.Id, entry.Name);
            exceptions?.Add(e);
        }

        return false;
    }

    private async Task<List<string>> Run(OutboxEntry entry, List<Exception>? exceptions, CancellationToken cancellationToken)
    {
        // During a rolling update, an older server may see the message of a newer one. So this is repeated like any other error.
        if (types.Find(entry.Name) is not { } type)
        {
            LogUnknown(_logger, entry.Id, entry.Name);
            exceptions?.Add(new InvalidOperationException($"Message {entry.Id} has the name '{entry.Name}', but no handler in this application listens to it."));
            return ["Unknown message name"];
        }

        object message;
        try
        {
            message = JsonSerializer.Deserialize(entry.Payload, type, Options.Json) ?? throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            // The text of the exception may contain a part of the message.
            LogUnreadable(_logger, entry.Id, entry.Name, type);
            exceptions?.Add(new InvalidOperationException($"Message {entry.Id} ('{entry.Name}') cannot be read as '{type}'."));
            return [e.GetType().FullName!];
        }

        _ = ActivityContext.TryParse(entry.TraceParent, null, isRemote: true, out var origin);
        List<string> errors = [];
        foreach (var listener in notifications.ListenersOf(type))
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Handle(listener, entry, message, origin, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any exception of a handler leads to another attempt.
            catch (Exception e)
#pragma warning restore CA1031
            {
                errors.Add(e.GetType().FullName!);
                exceptions?.Add(e);
                if (!_abort.IsCancellationRequested)
                {
                    LogHandlerFailed(_logger, e, listener.Handler, entry.Id, entry.Name, entry.Attempts);
                }
            }
        }

        return errors;
    }

    /// <summary>One handler in a scope and a transaction of its own. The entry in the inbox is part of that transaction.</summary>
    private async Task Handle(NotificationListener listener, OutboxEntry entry, object message, ActivityContext origin, CancellationToken cancellationToken)
    {
        // Around the whole transaction, not only the handler: messages that are collected while it is saved belong to the trace too.
        using var activity = s_source.StartActivity($"Deliver {TypeNames.Short(message.GetType())}", ActivityKind.Internal, origin);
        activity?.SetTag("velomediator.message.type", TypeNames.Full(message.GetType()));
        try
        {
            await HandleOnce(listener, entry, message, activity?.Context ?? origin, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_abort.IsCancellationRequested)
        {
            activity?.SetTag("velomediator.canceled", true); // The application stops. The message is delivered later.
            throw;
        }
        catch (Exception e)
        {
            // The text of the exception may contain a part of the message.
            activity?.SetTag("error.type", e.GetType().FullName).SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    private async Task HandleOnce(NotificationListener listener, OutboxEntry entry, object message, ActivityContext origin, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        if (entry.UserId is not null || entry.GroupId is not null)
        {
            Restore(scope.ServiceProvider.GetService<IRequestUser>(), entry); // first, because a context may ask for the group when it is created
        }

        var target = catalog.Find(listener.Handler.Assembly) ?? database;
        var context = target.Resolve(scope.ServiceProvider);
        await UnitOfWork.Run(
            target,
            context,
            scope.ServiceProvider,
            async ct =>
            {
                if (await Dialect.Of(context).TryAddInbox(context, entry.Id, InboxHandler.NameOf(listener.Handler), ct).ConfigureAwait(false))
                {
                    await listener.Invoke(scope.ServiceProvider, message, origin, ct).ConfigureAwait(false);
                }

                return true;
            },
            static _ => true,
            cancellationToken).ConfigureAwait(false);
    }

    private void Restore(IRequestUser? user, OutboxEntry entry)
    {
        if (user is IRestorableRequestUser restorable)
        {
            restorable.Restore(entry.UserId, entry.GroupId);
        }
        else if (!Interlocked.Exchange(ref _hasToldAboutUser, true))
        {
            LogUserNotRestored(_logger, user?.GetType());
        }
    }

    private async Task Fail(OutboxEntry entry, string error)
    {
        error = error.Length <= 400 ? error : error[..400];
        if (entry.Attempts >= Options.MaxAttempts)
        {
            await Finish(entry, s => s.SetProperty(static e => e.GivenUpAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.DueAt, (DateTimeOffset?)null).SetProperty(static e => e.LastError, error)).ConfigureAwait(false);
            LogGivenUp(_logger, entry.Id, entry.Name, entry.Attempts);
            return;
        }

        var seconds = Options.PauseAfter(entry.Attempts).TotalSeconds;
        await Finish(entry, s => s.SetProperty(static e => e.DueAt, e => DateTimeOffset.UtcNow.AddSeconds(seconds)).SetProperty(static e => e.LastError, error)).ConfigureAwait(false);
    }

    private async Task Finish(OutboxEntry entry, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<OutboxEntry>> set)
    {
        var updated = await InContext(
            (c, ct) => c.Set<OutboxEntry>().Where(e => e.Id == entry.Id && e.LeaseId == entry.LeaseId).ExecuteUpdateAsync(
                s =>
                {
                    set(s);
                    s.SetProperty(static e => e.LeaseId, (Guid?)null);
                },
                ct),
            CancellationToken.None).ConfigureAwait(false);
        if (updated == 0)
        {
            LogLeaseLost(_logger, entry.Id, entry.Name);
        }
    }

    private Task<int> Clean(CancellationToken cancellationToken) => InContext(
        async (context, ct) =>
        {
            var deleted = 0;
            if (context.Model.FindEntityType(typeof(IdempotencyEntry)) is not null)
            {
                var oldest = DateTimeOffset.UtcNow - Options.KeepResponses;
                deleted += await context.Set<IdempotencyEntry>().Where(e => e.CreatedAt < oldest).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }

            if (context.Model.FindEntityType(typeof(OutboxEntry)) is not null)
            {
                var oldest = DateTimeOffset.UtcNow - Options.KeepDelivered;
                deleted += await context.Set<OutboxEntry>().Where(e => e.DeliveredAt < oldest).ExecuteDeleteAsync(ct).ConfigureAwait(false);

                // While the message exists, it may be delivered again.
                deleted += await context.Set<InboxEntry>().Where(e => e.HandledAt < oldest && !context.Set<OutboxEntry>().Any(o => o.Id == e.MessageId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }

            if (Options.KeepAudit is { } keepAudit && context.Model.FindEntityType(typeof(AuditTableEntry)) is not null)
            {
                var oldest = DateTimeOffset.UtcNow - keepAudit;
                deleted += await context.Set<AuditTableEntry>().Where(e => e.StartedAt < oldest).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }

            return deleted;
        },
        cancellationToken);

    private async Task<T> InContext<T>(Func<DbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var context = database.Resolve(scope.ServiceProvider);
        return await context.Database.CreateExecutionStrategy().ExecuteAsync(0, (_, _, ct) => work(context, ct), null, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(1, LogLevel.Error, "The outbox of {Context} cannot be read. The worker tries again.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, string context);

    [LoggerMessage(2, LogLevel.Warning, "{Handler} failed for message {Id} ({Name}) in attempt {Attempt}")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, Type handler, Guid id, string name, int attempt);

    [LoggerMessage(3, LogLevel.Error, "Message {Id} ({Name}) was given up after {Attempts} attempts. RetryOutboxMessageAsync delivers it again.")]
    private static partial void LogGivenUp(ILogger logger, Guid id, string name, int attempts);

    [LoggerMessage(4, LogLevel.Warning, "Message {Id} has the name {Name}, but no handler in this application listens to it")]
    private static partial void LogUnknown(ILogger logger, Guid id, string name);

    [LoggerMessage(5, LogLevel.Warning, "Message {Id} ({Name}) cannot be read as {Type}")]
    private static partial void LogUnreadable(ILogger logger, Guid id, string name, Type type);

    [LoggerMessage(6, LogLevel.Warning, "The delivery of message {Id} ({Name}) took longer than its lease. Another worker may have delivered it too.")]
    private static partial void LogLeaseLost(ILogger logger, Guid id, string name);

    [LoggerMessage(8, LogLevel.Information, "Messages contain the user who caused them, but their handlers cannot see it, because {Type} does not implement IRestorableRequestUser")]
    private static partial void LogUserNotRestored(ILogger logger, Type? type);

    [LoggerMessage(7, LogLevel.Error, "The result of message {Id} ({Name}) could not be saved. It is delivered again after its lease.")]
    private static partial void LogNotRecorded(ILogger logger, Exception exception, Guid id, string name);
}
