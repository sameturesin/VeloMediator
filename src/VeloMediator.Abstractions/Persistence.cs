namespace VeloMediator;

/// <summary>
/// A notification that belongs to the change that caused it. Its handlers run inside the transaction of the command, before the commit:
/// either everything is saved or nothing. For work after the commit, use <see cref="IOutboxMessage"/>.
/// </summary>
public interface IDomainEvent : INotification;

/// <summary>
/// A notification that is stored together with the data and delivered after the commit, at least once, also when the process crashes
/// in between. The type needs a permanent name: <see cref="MessageNameAttribute"/>.
/// </summary>
/// <remarks>Each handler runs in a scope and a transaction of its own. A handler that fails is repeated; the others are not.</remarks>
public interface IOutboxMessage : INotification;

/// <summary>
/// An outbox message that must not overtake others: those with the same key are delivered one after the other, in the order in which they
/// were saved. Messages with different keys do not wait for each other.
/// </summary>
/// <remarks>
/// A message starts when all handlers have finished the one before it. So a message that fails holds back the later ones with its key, also
/// after it was given up, until somebody delivers it again or deletes it.
/// </remarks>
public interface IOrderedMessage : IOutboxMessage
{
    /// <summary>What the order belongs to, for example <c>order:7</c>. At most 200 characters. Implement it explicitly to keep it out of the stored JSON.</summary>
    string OrderingKey { get; }
}

/// <summary>An entity that remembers what happened to it. The events are published when the entity is saved.</summary>
public interface IHasDomainEvents
{
    /// <summary>What has happened since the last save. Each one is an <see cref="IDomainEvent"/> or an <see cref="IOutboxMessage"/>.</summary>
    IReadOnlyCollection<INotification> DomainEvents { get; }

    /// <summary>Forgets the events. Called right before they are published.</summary>
    void ClearDomainEvents();
}

/// <summary>
/// The permanent name of a stored message, with a version: <c>orders.order-cancelled.v1</c>. The database contains this name and not
/// that of the class, so the class can be renamed and moved.
/// </summary>
/// <param name="name">The name. At most 200 characters. Never use it again for something else.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class MessageNameAttribute(string name) : Attribute
{
    /// <summary>The name.</summary>
    public string Name { get; } = name;
}

/// <summary>A command that may arrive twice but must run once, for example because a client repeats a request whose answer was lost.</summary>
public interface IIdempotent
{
    /// <summary>
    /// The same for each repetition of one request, and different for each new one. Usually the client creates it and sends it in the
    /// header <c>Idempotency-Key</c>.
    /// </summary>
    string IdempotencyKey { get; }
}
