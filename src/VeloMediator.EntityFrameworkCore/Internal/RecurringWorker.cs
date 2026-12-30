using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VeloMediator.Behaviors;
using VeloMediator.Internal;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>One registration of <see cref="RecurringCommandExtensions.AddRecurringCommand{TResponse}"/>.</summary>
internal sealed class RecurringCommand
{
    private readonly CronSchedule _schedule;
    private readonly Func<DateTimeOffset, object> _create;

    public RecurringCommand(string name, string schedule, RecurringCommandOptions options, Func<DateTimeOffset, object> create, Func<ISender, object, CancellationToken, ValueTask<Failure?>> send)
    {
        _schedule = new(schedule, options.TimeZone);
        _create = create;
        (Name, Options, Send, Text) = (name, options, send, $"{schedule.Trim()} ({options.TimeZone.Id})");
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Text.Length, RecurringCommandEntry.MaxScheduleLength, nameof(schedule));
    }

    public string Name { get; }

    /// <summary>The schedule as the table shows it.</summary>
    public string Text { get; }

    public RecurringCommandOptions Options { get; }

    public Func<ISender, object, CancellationToken, ValueTask<Failure?>> Send { get; }

    public DateTimeOffset Next(DateTimeOffset after) => _schedule.Next(after)!.Value; // the constructor has checked that there is one

    public object Create(DateTimeOffset plannedFor) => _create(TimeZoneInfo.ConvertTime(plannedFor, Options.TimeZone)) ?? throw new InvalidOperationException($"The recurring command '{Name}' was created as null.");
}

/// <summary>Runs the recurring commands. Any number of processes may do this for the same database.</summary>
internal sealed partial class RecurringWorker(IEnumerable<RecurringCommand> commands, IServiceProvider services, ILoggerFactory loggers) : BackgroundService
{
    private static readonly TimeSpan s_pollingInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_shortestWait = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_lastMoment = TimeSpan.FromSeconds(2);

    // During a rolling update, an old server that restarts may put its schedule back. When it is gone, the new one must return.
    private static readonly TimeSpan s_patience = TimeSpan.FromMinutes(10);

    // The same name as in the core, so that an application names one source only.
    private static readonly ActivitySource s_source = new("VeloMediator", typeof(RecurringWorker).Assembly.GetName().Version?.ToString(3));

    private readonly ILogger _logger = loggers.CreateLogger("VeloMediator.Recurring");
    private readonly CancellationTokenSource _abort = new();

    /// <summary>Starts nothing new, and gives running commands as much time as the host allows.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        if (ExecuteTask is { IsCompleted: false } execution)
        {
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

        // An exception here is a mistake in the setup. It stops the application, as the host does for every background service.
        var groups = commands.GroupBy(c => DatabaseServices.Find(services, c.Create(DateTimeOffset.UtcNow).GetType())).Where(static g => g.Key.Options.RunWorker).ToArray();
        foreach (var group in groups)
        {
            await InContext(
                group.Key,
                static (c, _) => c.Model.FindEntityType(typeof(RecurringCommandEntry)) is not null ? Task.FromResult(0) : throw new InvalidOperationException(
                    $"'{c.GetType().Name}' has no table for recurring commands. Call modelBuilder.AddRecurringCommandTable() in OnModelCreating and add a migration."),
                stoppingToken).ConfigureAwait(false);
        }

        await Task.WhenAll(groups.Select(g => Loop(g.Key, [.. g.Select(static c => new Watched(c))], stoppingToken))).ConfigureAwait(false);
    }

    private async Task Loop(Database database, Watched[] all, CancellationToken stoppingToken)
    {
        string[] names = [.. all.Select(static w => w.Command.Name)];
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = s_pollingInterval;
            try
            {
                var entries = await InContext(database, (c, ct) => c.Set<RecurringCommandEntry>().AsNoTracking().Where(e => names.Contains(e.Name)).ToDictionaryAsync(static e => e.Name, StringComparer.Ordinal, ct), stoppingToken).ConfigureAwait(false);
                foreach (var watched in all.Where(static w => w.Running.IsCompleted))
                {
                    if (await Prepare(database, watched, entries.GetValueOrDefault(watched.Command.Name), stoppingToken).ConfigureAwait(false) is not { } due)
                    {
                        continue;
                    }

                    var left = due - DateTimeOffset.UtcNow;
                    if (left <= TimeSpan.Zero)
                    {
                        watched.Running = Task.Run(() => TryRun(database, watched.Command, stoppingToken), CancellationToken.None);
                    }

                    wait = left < wait ? left : wait;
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
            }

            // A command that is due by the clock of this machine may not be due yet by that of the database. The end of a run may set a new time.
            using var next = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            await Task.WhenAny([Task.Delay(wait > s_shortestWait ? wait : s_shortestWait, next.Token), .. all.Select(static w => w.Running).Where(static t => !t.IsCompleted)]).ConfigureAwait(false);
            await next.CancelAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(all.Select(static w => w.Running)).ConfigureAwait(false);
    }

    /// <summary>Makes sure that the table has the command with the schedule of this application.</summary>
    /// <returns>When it is due, or null when this application must not run it now.</returns>
    private static async Task<DateTimeOffset?> Prepare(Database database, Watched watched, RecurringCommandEntry? entry, CancellationToken cancellationToken)
    {
        var command = watched.Command;
        var first = command.Next(DateTimeOffset.UtcNow);
        if (entry is null)
        {
            _ = await InContext(database, (c, ct) => Dialect.Of(c).TryAddRecurring(c, command.Name, command.Text, first, ct), cancellationToken).ConfigureAwait(false);
            return first;
        }

        if (entry.Schedule == command.Text)
        {
            watched.OtherSince = null;
            watched.IsNew = false;
            return entry.DueAt;
        }

        watched.OtherSince ??= Stopwatch.GetTimestamp();
        if (watched.IsNew || Stopwatch.GetElapsedTime(watched.OtherSince.Value) > s_patience)
        {
            // Not while it runs: the end of that run writes the next time by the other schedule.
            var updated = await InContext(
                database,
                (c, ct) => c.Set<RecurringCommandEntry>().Where(e => e.Name == command.Name && e.Schedule != command.Text && (e.LeaseId == null || e.DueAt <= DateTimeOffset.UtcNow)).ExecuteUpdateAsync(
                    s => s.SetProperty(static e => e.Schedule, command.Text).SetProperty(static e => e.PlannedFor, first).SetProperty(static e => e.DueAt, first)
                        .SetProperty(static e => e.LeaseId, (Guid?)null).SetProperty(static e => e.Attempts, 0),
                    ct),
                cancellationToken).ConfigureAwait(false);
            return updated == 1 ? first : null;
        }

        return null;
    }

    /// <summary>Runs the command once if no other server does. Never throws.</summary>
    private async Task TryRun(Database database, RecurringCommand command, CancellationToken stoppingToken)
    {
        var lease = Guid.NewGuid();
        try
        {
            var seconds = command.Options.Lease.TotalSeconds;
            var claimed = await InContext(
                database,
                (c, ct) => c.Set<RecurringCommandEntry>().Where(e => e.Name == command.Name && e.Schedule == command.Text && e.DueAt <= DateTimeOffset.UtcNow).ExecuteUpdateAsync(
                    s => s.SetProperty(static e => e.LeaseId, lease).SetProperty(static e => e.Attempts, static e => e.Attempts + 1)
                        .SetProperty(static e => e.StartedAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.DueAt, e => DateTimeOffset.UtcNow.AddSeconds(seconds)),
                    ct),
                stoppingToken).ConfigureAwait(false);
            if (claimed == 0)
            {
                return;
            }

            var entry = await InContext(database, (c, ct) => c.Set<RecurringCommandEntry>().AsNoTracking().SingleAsync(e => e.Name == command.Name, ct), CancellationToken.None).ConfigureAwait(false);
            if (entry.LeaseId == lease)
            {
                await Run(database, command, entry, lease).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application stops.
        }
#pragma warning disable CA1031 // Nothing is lost: the run starts again after the lease.
        catch (Exception e)
#pragma warning restore CA1031
        {
            LogNotRecorded(_logger, e, command.Name);
        }
    }

    private async Task Run(Database database, RecurringCommand command, RecurringCommandEntry entry, Guid lease)
    {
        if (entry.Attempts == 1 && command.Options.SkipAfter is { } limit && DateTimeOffset.UtcNow - entry.PlannedFor > limit)
        {
            LogSkipped(_logger, command.Name, entry.PlannedFor);
            await Finish(s => Advance(s, command, entry)).ConfigureAwait(false);
            return;
        }

        if (entry.Attempts > command.Options.MaxAttempts)
        {
            // The attempts before did not fail: they never came back, for example because the process was killed.
            LogGivenUp(_logger, command.Name, entry.PlannedFor, entry.Attempts - 1);
            await Finish(s => Failed(Advance(s, command, entry), "crash")).ConfigureAwait(false);
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_abort.Token);
        stop.CancelAfter(command.Options.TimeLimit);
        string error;
        Exception? exception = null;
        try
        {
            if (await Execute(database, command, entry, lease, stop).ConfigureAwait(false) is not { } failure)
            {
                LogSucceeded(_logger, command.Name, entry.PlannedFor);
                return;
            }

            error = failure.Code;
        }
#pragma warning disable CA1031 // Any exception leads to another attempt.
        catch (Exception e)
#pragma warning restore CA1031
        {
            (error, exception) = e switch
            {
                RequestFailedException failed => (failed.Failure.Code, null),
                OperationCanceledException when stop.IsCancellationRequested => ("timeout", null),
                _ => (e.GetType().FullName!, e),
            };
        }

        if (_abort.IsCancellationRequested)
        {
            // The shutdown is not the fault of the command. Another server may start again at once.
            await Finish(static s => s.SetProperty(static e => e.Attempts, static e => e.Attempts - 1).SetProperty(static e => e.DueAt, static e => DateTimeOffset.UtcNow)).ConfigureAwait(false);
            return;
        }

        error = error.Length <= 400 ? error : error[..400];
        LogFailed(_logger, exception, command.Name, entry.PlannedFor, entry.Attempts, error);
        if (entry.Attempts >= command.Options.MaxAttempts)
        {
            LogGivenUp(_logger, command.Name, entry.PlannedFor, entry.Attempts);
            await Finish(s => Failed(Advance(s, command, entry), error)).ConfigureAwait(false);
            return;
        }

        var pause = Math.Min(command.Options.RetryDelay.TotalSeconds * Math.Pow(2, entry.Attempts - 1), TimeSpan.FromDays(1).TotalSeconds);
        await Finish(s => Failed(s, error).SetProperty(static e => e.DueAt, e => DateTimeOffset.UtcNow.AddSeconds(pause))).ConfigureAwait(false);

        static Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry> Failed(Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry> s, string error)
            => s.SetProperty(static e => e.FailedAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.LastError, error);

        async Task Finish(Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry>> set)
        {
            if (await InContext(database, (c, ct) => Release(c, command, lease, set, ct), CancellationToken.None).ConfigureAwait(false) == 0)
            {
                LogLeaseLost(_logger, command.Name);
            }
        }
    }

    /// <summary>
    /// Sends the command and notes the success in one transaction. A server that was too slow and has lost its lease cannot commit, because
    /// it cannot write the note.
    /// </summary>
    private async Task<Failure?> Execute(Database database, RecurringCommand command, RecurringCommandEntry entry, Guid lease, CancellationTokenSource stop)
    {
        var message = command.Create(entry.PlannedFor);
        Activity.Current = null; // every run is a trace of its own
        using var activity = s_source.StartActivity($"Run {TypeNames.Short(message.GetType())}", ActivityKind.Internal, default(ActivityContext));
        activity?.SetTag("velomediator.message.type", TypeNames.Full(message.GetType())).SetTag("velomediator.recurring.name", command.Name);
        await using var scope = services.CreateAsyncScope();
        if (command.Options.UserId is not null || command.Options.GroupId is not null)
        {
            var user = scope.ServiceProvider.GetService<IRequestUser>() as IRestorableRequestUser
                ?? throw new InvalidOperationException($"The recurring command '{command.Name}' runs as a user, but the IRequestUser of this application does not implement IRestorableRequestUser.");
            user.Restore(command.Options.UserId, command.Options.GroupId); // first, because a context may ask for the group when it is created
        }

        var context = database.Resolve(scope.ServiceProvider);
        try
        {
            var failure = await UnitOfWork.Run(
                database,
                context,
                scope.ServiceProvider,
                async ct =>
                {
                    var renewal = new Renewal(this, database, command, lease, stop);
                    Failure? failure;
                    await using (renewal.ConfigureAwait(false))
                    {
                        failure = await command.Send(scope.ServiceProvider.GetRequiredService<ISender>(), message, ct).ConfigureAwait(false);
                    }

                    // After the renewal has ended, because both change the same row.
                    return failure is not null || await Release(context, command, lease, s => Advance(s, command, entry).SetProperty(static e => e.SucceededAt, static e => DateTimeOffset.UtcNow).SetProperty(static e => e.LastError, (string?)null), ct).ConfigureAwait(false) == 1
                        ? failure
                        : throw new InvalidOperationException($"The recurring command '{command.Name}' has lost its lease, so another server may run it. Its changes were taken back.");
                },
                static f => f is null,
                stop.Token).ConfigureAwait(false);
            if (failure is { Kind: FailureKind.Unexpected or FailureKind.Unavailable })
            {
                activity?.SetStatus(ActivityStatusCode.Error);
            }

            return failure;
        }
        catch (Exception e)
        {
            // The text of the exception may contain a part of the message.
            _ = _abort.IsCancellationRequested ? activity?.SetTag("velomediator.canceled", true) : activity?.SetTag("error.type", e.GetType().FullName).SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    /// <summary>
    /// The next time counts from now on, so runs that were missed meanwhile are left out. It also counts from the planned time: the clock of
    /// this machine may be behind the one of the database, and the same run must not come again.
    /// </summary>
    private static Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry> Advance(Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry> set, RecurringCommand command, RecurringCommandEntry entry)
    {
        var now = DateTimeOffset.UtcNow;
        var next = command.Next(entry.PlannedFor > now ? entry.PlannedFor : now);
        return set.SetProperty(static e => e.PlannedFor, next).SetProperty(static e => e.DueAt, next).SetProperty(static e => e.Attempts, 0);
    }

    private static Task<int> Release(DbContext context, RecurringCommand command, Guid lease, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<RecurringCommandEntry>> set, CancellationToken cancellationToken)
        => context.Set<RecurringCommandEntry>().Where(e => e.Name == command.Name && e.LeaseId == lease).ExecuteUpdateAsync(
            s =>
            {
                set(s);
                s.SetProperty(static e => e.LeaseId, (Guid?)null);
            },
            cancellationToken);

    private static async Task<T> InContext<T>(Database database, Func<DbContext, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var scope = database.Root.CreateAsyncScope();
        var context = database.Resolve(scope.ServiceProvider);
        return await context.Database.CreateExecutionStrategy().ExecuteAsync(0, (_, _, ct) => work(context, ct), null, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(1, LogLevel.Error, "The recurring commands of {Context} cannot be read. The worker tries again.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, string context);

    [LoggerMessage(2, LogLevel.Information, "Recurring command {Name}, planned for {PlannedFor:u}, succeeded")]
    private static partial void LogSucceeded(ILogger logger, string name, DateTimeOffset plannedFor);

    [LoggerMessage(3, LogLevel.Warning, "Recurring command {Name}, planned for {PlannedFor:u}, failed in attempt {Attempt}: {Error}")]
    private static partial void LogFailed(ILogger logger, Exception? exception, string name, DateTimeOffset plannedFor, int attempt, string error);

    [LoggerMessage(4, LogLevel.Error, "Recurring command {Name}, planned for {PlannedFor:u}, was given up after {Attempts} attempts. RunRecurringCommandNowAsync starts it again.")]
    private static partial void LogGivenUp(ILogger logger, string name, DateTimeOffset plannedFor, int attempts);

    [LoggerMessage(5, LogLevel.Warning, "Recurring command {Name}, planned for {PlannedFor:u}, was left out, because it could not start in time")]
    private static partial void LogSkipped(ILogger logger, string name, DateTimeOffset plannedFor);

    [LoggerMessage(6, LogLevel.Warning, "Recurring command {Name} has lost its lease. Another server may have run it too.")]
    private static partial void LogLeaseLost(ILogger logger, string name);

    [LoggerMessage(7, LogLevel.Error, "The result of recurring command {Name} could not be saved. It starts again after its lease.")]
    private static partial void LogNotRecorded(ILogger logger, Exception exception, string name);

    /// <summary>A command and what this process knows about it.</summary>
    private sealed class Watched(RecurringCommand command)
    {
        public RecurringCommand Command => command;

        public Task Running { get; set; } = Task.CompletedTask;

        /// <summary>Until this application has seen its own schedule in the table, it puts it there.</summary>
        public bool IsNew { get; set; } = true;

        public long? OtherSince { get; set; }
    }

    /// <summary>
    /// Extends the lease while the command runs, so that a long command needs no long lease and a crash is noticed soon. When that is not
    /// possible, the command is canceled before another server may start it.
    /// </summary>
    private sealed class Renewal : IAsyncDisposable
    {
        private readonly CancellationTokenSource _end = new();
        private readonly Task _loop;

        public Renewal(RecurringWorker worker, Database database, RecurringCommand command, Guid lease, CancellationTokenSource stop) => _loop = Task.Run(() => Loop(worker, database, command, lease, stop));

        public async ValueTask DisposeAsync()
        {
            await _end.CancelAsync().ConfigureAwait(false);
            await _loop.ConfigureAwait(false);
            _end.Dispose();
        }

        private async Task Loop(RecurringWorker worker, Database database, RecurringCommand command, Guid lease, CancellationTokenSource stop)
        {
            var (length, last) = (command.Options.Lease, Stopwatch.GetTimestamp());
            var seconds = length.TotalSeconds;
            while (true)
            {
                await Task.Delay(length / 4, _end.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (_end.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    var now = Stopwatch.GetTimestamp();
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
                    limit.CancelAfter(length / 4);
                    if (await InContext(
                        database,
                        (c, ct) => c.Set<RecurringCommandEntry>().Where(e => e.Name == command.Name && e.LeaseId == lease).ExecuteUpdateAsync(s => s.SetProperty(static e => e.DueAt, e => DateTimeOffset.UtcNow.AddSeconds(seconds)), ct),
                        limit.Token).ConfigureAwait(false) == 0)
                    {
                        await stop.CancelAsync().ConfigureAwait(false);
                        return;
                    }

                    last = now;
                }
#pragma warning disable CA1031 // The database may be away for a moment.
                catch (Exception e)
#pragma warning restore CA1031
                {
                    if (_end.IsCancellationRequested)
                    {
                        return;
                    }

                    LogUnavailable(worker._logger, e, database.ContextType.Name);
                    if (Stopwatch.GetElapsedTime(last) > length * 0.7)
                    {
                        await stop.CancelAsync().ConfigureAwait(false);
                        return;
                    }
                }
            }
        }
    }
}
