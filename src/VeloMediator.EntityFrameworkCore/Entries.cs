using VeloMediator.Behaviors;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>A stored message that waits for its delivery, was delivered, or was given up.</summary>
public sealed class OutboxEntry
{
    internal const int MaxKeyLength = 200;

    private OutboxEntry()
    {
    }

    internal OutboxEntry(IOutboxMessage message, string name, string payload, string? traceParent, DateTimeOffset? deliverAt)
    {
        if (message is IOrderedMessage ordered)
        {
            OrderingKey = ordered.OrderingKey is { Length: > 0 and <= MaxKeyLength } key ? key : throw new ArgumentException($"The ordering key of '{message.GetType()}' must have 1 to {MaxKeyLength} characters.", nameof(message));
        }

        (Message, Name, Payload, TraceParent) = (message, name, payload, traceParent);
        if (deliverAt > DateTimeOffset.UnixEpoch)
        {
            DueAt = deliverAt.Value.ToUniversalTime(); // PostgreSQL stores no other offset
        }
    }

    /// <summary>The permanent identifier of the message.</summary>
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>The name from <see cref="MessageNameAttribute"/>.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The message as JSON.</summary>
    public string Payload { get; private set; } = "";

    /// <summary>When the message was created, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>The trace in which the message was created, or null.</summary>
    public string? TraceParent { get; private set; }

    /// <summary>Who caused the message, by <see cref="VeloMediator.Behaviors.IRequestUser"/>, or null.</summary>
    public string? UserId { get; internal set; }

    /// <summary>The group of the user, or null.</summary>
    public string? GroupId { get; internal set; }

    /// <summary>The key of an <see cref="IOrderedMessage"/>, or null.</summary>
    public string? OrderingKey { get; private set; }

    /// <summary>The place among the messages with the same key, or null without a key. Later messages have higher ones.</summary>
    public long? Position { get; internal set; }

    /// <summary>How often a delivery was started.</summary>
    public int Attempts { get; private set; }

    /// <summary>When the next delivery may start; 1970 means as soon as possible. While a delivery runs, this is the end of its lease. Null when nothing is left to do.</summary>
    public DateTimeOffset? DueAt { get; private set; } = DateTimeOffset.UnixEpoch;

    /// <summary>The delivery that is running, or null.</summary>
    public Guid? LeaseId { get; private set; }

    /// <summary>When all handlers had succeeded, or null.</summary>
    public DateTimeOffset? DeliveredAt { get; private set; }

    /// <summary>When the last attempt failed and the message was given up, or null.</summary>
    public DateTimeOffset? GivenUpAt { get; private set; }

    /// <summary>The type names of the exceptions of the last failed attempt, never their texts. Null when nothing has failed.</summary>
    public string? LastError { get; private set; }

    /// <summary>The object itself, only until it is saved.</summary>
    internal IOutboxMessage? Message { get; }
}

/// <summary>Remembers that a handler has finished a message, so that it does not handle it again.</summary>
public sealed class InboxEntry
{
    private InboxEntry()
    {
    }

    /// <summary>The identifier of the message.</summary>
    public Guid MessageId { get; private set; }

    /// <summary>The full name of the handler class.</summary>
    public string Handler { get; private set; } = "";

    /// <summary>When the handler finished, in UTC.</summary>
    public DateTimeOffset HandledAt { get; private set; }
}

/// <summary>Remembers the answer of a command, so that a repetition gets the same one.</summary>
public sealed class IdempotencyEntry
{
    private IdempotencyEntry()
    {
    }

    /// <summary>A hash of the user, the type of the command and the key.</summary>
#pragma warning disable CA1819 // A column of the database.
    public byte[] Id { get; private set; } = [];

    /// <summary>A hash of the content, which must be the same in each repetition.</summary>
    public byte[] ContentHash { get; private set; } = [];
#pragma warning restore CA1819

    /// <summary>The name of the command.</summary>
    public string Command { get; private set; } = "";

    /// <summary>The response as JSON.</summary>
    public string? Response { get; private set; }

    /// <summary>When the command ran, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>The state of one recurring command.</summary>
public sealed class RecurringCommandEntry
{
    internal const int MaxNameLength = 200;
    internal const int MaxScheduleLength = 400;

    private RecurringCommandEntry()
    {
    }

    /// <summary>The name of the recurring command.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The schedule and its time zone. When an application starts with another one, it takes effect.</summary>
    public string Schedule { get; private set; } = "";

    /// <summary>The time of the next run by the schedule. While the command runs or is repeated, the time of this run.</summary>
    public DateTimeOffset PlannedFor { get; private set; }

    /// <summary>When the next attempt may start. While the command runs, this is the end of its lease, which is extended all the time.</summary>
    public DateTimeOffset DueAt { get; private set; }

    /// <summary>The attempt that is running, or null.</summary>
    public Guid? LeaseId { get; private set; }

    /// <summary>How often this run was started.</summary>
    public int Attempts { get; private set; }

    /// <summary>When the last attempt started, or null.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>When the command last succeeded, or null.</summary>
    public DateTimeOffset? SucceededAt { get; private set; }

    /// <summary>When the command last failed, or null.</summary>
    public DateTimeOffset? FailedAt { get; private set; }

    /// <summary>The code of the failure or the type name of the exception of the last attempt, never its text. Null after a success.</summary>
    public string? LastError { get; private set; }
}

/// <summary>One command in the audit table: who, when, and how it ended. Never its content.</summary>
public sealed class AuditTableEntry
{
    internal const int MaxTextLength = 400;
    internal const int MaxUserLength = 450; // the longest key that an index of SQL Server allows together with a time

    private AuditTableEntry()
    {
    }

    internal AuditTableEntry(AuditEntry entry)
    {
        (Command, UserId, GroupId) = (Limited(entry.Command)!, entry.UserId, entry.GroupId);
        (StartedAt, DurationMilliseconds) = (entry.StartedAt.ToUniversalTime(), entry.Duration.TotalMilliseconds); // PostgreSQL stores no other offset
        (Outcome, Reason, TraceId) = (entry.Outcome, Limited(entry.Reason), entry.TraceId);

        static string? Limited(string? text) => text is { Length: > MaxTextLength } ? text[..MaxTextLength] : text;
    }

    /// <summary>The identifier of the entry.</summary>
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>The full name of the command type.</summary>
    public string Command { get; private set; } = "";

    /// <summary>The user, or null when nobody was signed in.</summary>
    public string? UserId { get; private set; }

    /// <summary>The group of the user, or null.</summary>
    public string? GroupId { get; private set; }

    /// <summary>When the command started, in UTC.</summary>
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>How long it took.</summary>
    public double DurationMilliseconds { get; private set; }

    /// <summary>How it ended. The column contains the name.</summary>
    public AuditOutcome Outcome { get; private set; }

    /// <summary>The code of the failure or the type name of the exception, or null.</summary>
    public string? Reason { get; private set; }

    /// <summary>The trace that the command belongs to, or null.</summary>
    public string? TraceId { get; private set; }
}
