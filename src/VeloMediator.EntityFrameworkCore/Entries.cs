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
