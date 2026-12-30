using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

/// <summary>
/// The notifications of an application and their handlers, one by one. Infrastructure for packages that deliver notifications in their
/// own way, such as an outbox. Applications use <see cref="IPublisher"/>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INotificationCatalog
{
    /// <summary>All notification types that have a handler.</summary>
    IReadOnlyCollection<Type> Notifications { get; }

    /// <summary>The handlers of a notification type in the order of their registration, or none.</summary>
    /// <param name="notification">The exact type of the notification.</param>
    /// <returns>The handlers.</returns>
    IReadOnlyList<NotificationListener> ListenersOf(Type notification);
}

/// <summary>The queries of an application. Infrastructure for packages that offer them in another way, such as tools for an AI model.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IQueryCatalog
{
    /// <summary>All types of queries that have a handler, without the stream queries, each with the type of its response.</summary>
    IReadOnlyDictionary<Type, Type> Queries { get; }
}

/// <summary>One handler of a notification with the behaviors in front of it.</summary>
/// <param name="handler">The class of the handler.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NotificationListener(Type handler)
{
    /// <summary>The class of the handler.</summary>
    public Type Handler { get; } = handler;

    /// <summary>Runs the behaviors and the handler.</summary>
    /// <param name="services">The provider of a scope.</param>
    /// <param name="notification">The notification. Its type must be exactly the one that was asked for.</param>
    /// <param name="origin">The place in a trace where the notification was created, or the default value.</param>
    /// <param name="cancellationToken">Stops the handler.</param>
    /// <returns>A task that ends when the handler is done.</returns>
    public abstract ValueTask Invoke(IServiceProvider services, object notification, ActivityContext origin, CancellationToken cancellationToken);
}
