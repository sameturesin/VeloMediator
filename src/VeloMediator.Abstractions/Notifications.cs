using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

/// <summary>Something that has happened. Any number of handlers may listen, also none.</summary>
/// <remarks>Choose how the handlers run with <see cref="NotificationStrategyAttribute"/>.</remarks>
public interface INotification;

/// <summary>Listens to one type of notification. The class may be <see langword="internal"/>.</summary>
/// <typeparam name="TNotification">The exact type of the notification. Handlers for a base type are not called.</typeparam>
public interface INotificationHandler<in TNotification>
    where TNotification : INotification
{
    /// <summary>Handles the notification.</summary>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">Signals that the publisher no longer waits.</param>
    /// <returns>A task that ends when the work is done.</returns>
    ValueTask Handle(TNotification notification, CancellationToken cancellationToken);
}

/// <summary>
/// Runs around each handler of a notification, not once around the whole publish. It lives in the same scope as the handler it wraps.
/// </summary>
/// <typeparam name="TNotification">The type of the notification.</typeparam>
public interface INotificationBehavior<TNotification>
    where TNotification : INotification
{
    /// <summary>Runs the behavior.</summary>
    /// <param name="notification">The notification.</param>
    /// <param name="next">The rest of the pipeline of this handler.</param>
    /// <param name="cancellationToken">Signals that the publisher no longer waits.</param>
    /// <returns>A task that ends when the work is done.</returns>
    ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken);
}

/// <summary>How the handlers of a notification run.</summary>
public enum PublishStrategy
{
    /// <summary>One after the other in the scope of the publisher. The first exception stops the rest. The default.</summary>
    Sequential = 0,

    /// <summary>One after the other in the scope of the publisher. All of them run; exceptions arrive together in an <see cref="AggregateException"/>.</summary>
    SequentialContinueOnError = 1,

    /// <summary>
    /// At the same time, each in a scope of its own, because a <c>DbContext</c> cannot be shared between threads. All of them run;
    /// exceptions arrive together in an <see cref="AggregateException"/>.
    /// </summary>
    Parallel = 2,

    /// <summary>
    /// Later, after <c>Publish</c> has returned, each in a scope of its own. Exceptions are logged. The queue is in memory: when the
    /// process crashes, waiting notifications are lost.
    /// </summary>
    Background = 3,
}

/// <summary>Chooses how the handlers of a notification run. Without it they run one after the other.</summary>
/// <param name="strategy">The strategy.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class NotificationStrategyAttribute(PublishStrategy strategy) : Attribute
{
    /// <summary>The strategy.</summary>
    public PublishStrategy Strategy => strategy;
}

/// <summary>Publishes notifications to their handlers.</summary>
public interface IPublisher
{
    /// <summary>Publishes a notification to all handlers of its exact type.</summary>
    /// <typeparam name="TNotification">The type of the notification.</typeparam>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">Signals that the publisher no longer waits.</param>
    /// <returns>A task that ends as the strategy of the notification says.</returns>
    ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification;

    /// <summary>Publishes a notification whose type is known only at run time.</summary>
    /// <param name="notification">An object that implements <see cref="INotification"/>.</param>
    /// <param name="cancellationToken">Signals that the publisher no longer waits.</param>
    /// <returns>A task that ends as the strategy of the notification says.</returns>
    ValueTask Publish(object notification, CancellationToken cancellationToken = default);
}

/// <summary>Sends requests and publishes notifications. Inject <see cref="ISender"/> or <see cref="IPublisher"/> when one of them is enough.</summary>
public interface IMediator : ISender, IPublisher;

/// <summary>One step in front of a notification handler. Infrastructure of the VeloMediator runtime; not meant to be implemented by applications.</summary>
/// <typeparam name="TNotification">The type of the notification.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NotificationNode<TNotification>
    where TNotification : INotification
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>A task that ends when the work is done.</returns>
    public abstract ValueTask Invoke(IServiceProvider services, TNotification notification, CancellationToken cancellationToken);
}

/// <summary>The rest of the pipeline of one notification handler.</summary>
/// <typeparam name="TNotification">The type of the notification.</typeparam>
public readonly struct NotificationPipeline<TNotification>
    where TNotification : INotification
{
    private readonly NotificationNode<TNotification> _node;
    private readonly IServiceProvider _services;

    /// <summary>Used by the VeloMediator runtime. In a unit test use <see cref="From"/>.</summary>
    /// <param name="node">The next step.</param>
    /// <param name="services">The provider of the current scope.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public NotificationPipeline(NotificationNode<TNotification> node, IServiceProvider services) => (_node, _services) = (node, services);

    /// <summary>Runs the rest of the pipeline.</summary>
    /// <param name="notification">The notification to pass on.</param>
    /// <param name="cancellationToken">The token to pass on.</param>
    /// <returns>A task that ends when the work is done.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask Invoke(TNotification notification, CancellationToken cancellationToken) => _node.Invoke(_services, notification, cancellationToken);

    /// <summary>Creates a pipeline from a delegate, so that a unit test can call a behavior without a container.</summary>
    /// <param name="next">What to run in place of the rest of the pipeline.</param>
    /// <returns>A pipeline that calls <paramref name="next"/>.</returns>
#pragma warning disable CA1000 // The type argument is always known where a behavior is tested.
    public static NotificationPipeline<TNotification> From(Func<TNotification, CancellationToken, ValueTask> next)
#pragma warning restore CA1000
    {
        ArgumentNullException.ThrowIfNull(next);
        return new(new DelegateNode(next), EmptyServices.Instance);
    }

    private sealed class DelegateNode(Func<TNotification, CancellationToken, ValueTask> next) : NotificationNode<TNotification>
    {
        public override ValueTask Invoke(IServiceProvider services, TNotification notification, CancellationToken cancellationToken) => next(notification, cancellationToken);
    }
}
