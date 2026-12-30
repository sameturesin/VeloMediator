using Microsoft.EntityFrameworkCore;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>How many messages of an outbox are not delivered, and why. Each message is counted once.</summary>
public sealed class OutboxStatus
{
    internal OutboxStatus()
    {
    }

    /// <summary>Messages that could be delivered now and wait for a worker. Many of them, or old ones, mean that the workers do not keep up or do not run.</summary>
    public int Waiting { get; internal init; }

    /// <summary>Messages whose handlers are running.</summary>
    public int Running { get; internal init; }

    /// <summary>Messages that have failed and wait for their next attempt.</summary>
    public int Retrying { get; internal init; }

    /// <summary>Messages that are meant for later.</summary>
    public int Scheduled { get; internal init; }

    /// <summary>
    /// Messages that have failed too often. Nothing happens to them until somebody calls
    /// <see cref="MediatorDatabaseExtensions.RetryAllOutboxMessagesAsync"/>, or deletes them with
    /// <see cref="MediatorDatabaseExtensions.CancelOutboxMessageAsync"/>.
    /// </summary>
    public int GivenUp { get; internal init; }

    /// <summary>For how long the oldest one of <see cref="Waiting"/> could have been delivered. Zero when there is none.</summary>
    public TimeSpan OldestWaiting { get; internal init; }

    internal static async Task<OutboxStatus> Read(DbContext context, CancellationToken cancellationToken)
    {
        // One statement, so that a message which moves on in the meantime is not counted twice. The clock is that of the database.
        var row = await context.Set<OutboxEntry>().Where(static e => e.DeliveredAt == null).GroupBy(static _ => 1).Select(static g => new
        {
            Now = DateTimeOffset.UtcNow,
            GivenUp = g.Count(static e => e.GivenUpAt != null),
            Waiting = g.Count(static e => e.DueAt <= DateTimeOffset.UtcNow),
            Running = g.Count(static e => e.DueAt > DateTimeOffset.UtcNow && e.LeaseId != null),
            Retrying = g.Count(static e => e.DueAt > DateTimeOffset.UtcNow && e.LeaseId == null && e.Attempts > 0),
            Scheduled = g.Count(static e => e.DueAt > DateTimeOffset.UtcNow && e.LeaseId == null && e.Attempts == 0),
            // A message without a time of its own is due since it was created.
            Oldest = g.Min(static e => e.DueAt <= DateTimeOffset.UtcNow ? (e.DueAt == DateTimeOffset.UnixEpoch ? e.CreatedAt : e.DueAt) : null),
        }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? new() : new()
        {
            Waiting = row.Waiting,
            Running = row.Running,
            Retrying = row.Retrying,
            Scheduled = row.Scheduled,
            GivenUp = row.GivenUp,
            OldestWaiting = row.Oldest is { } oldest && oldest < row.Now ? row.Now - oldest : TimeSpan.Zero, // CreatedAt comes from another clock
        };
    }
}
