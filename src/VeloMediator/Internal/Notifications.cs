using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>The last step in front of a notification handler. Infrastructure for generated code.</summary>
/// <typeparam name="TNotification">The notification.</typeparam>
/// <typeparam name="THandler">The handler.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NotificationHandlerNode<TNotification, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler> : NotificationNode<TNotification>
    where TNotification : INotification
    where THandler : class, INotificationHandler<TNotification>
{
    // As in HandlerNode: only a singleton is kept, and only after it was constructed successfully.
    private THandler? _singleton;

    internal bool IsSingleton;

    /// <summary>Gets the handler for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The handler.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected THandler Resolve(IServiceProvider services) => _singleton ?? Get(services);

    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.NoInlining)]
    private THandler Get(IServiceProvider services)
    {
        var handler = services.GetRequiredService<THandler>();
        if (IsSingleton)
        {
            _singleton = handler;
        }

        return handler;
    }
}

/// <summary>The step that runs a notification behavior. Infrastructure for generated code.</summary>
/// <typeparam name="TNotification">The notification.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NotificationBehaviorNode<TNotification> : NotificationNode<TNotification>, IBehaviorNode
    where TNotification : INotification
{
    private protected NotificationBehaviorNode(ServiceLifetime lifetime) => Lifetime = lifetime;

    internal NotificationNode<TNotification> NextNode = null!;

    internal readonly ServiceLifetime Lifetime;

    ServiceLifetime IBehaviorNode.Lifetime => Lifetime;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    Type IBehaviorNode.BehaviorType => BehaviorType;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    internal abstract Type BehaviorType { get; }

    /// <summary>The steps after this one.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The rest of the pipeline.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected NotificationPipeline<TNotification> Next(IServiceProvider services) => new(NextNode, services);
}

/// <summary>The step that runs a notification behavior of a known type. Infrastructure for generated code.</summary>
/// <typeparam name="TNotification">The notification.</typeparam>
/// <typeparam name="TBehavior">The closed behavior.</typeparam>
/// <param name="lifetime">The lifetime of the behavior.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NotificationBehaviorNode<TNotification, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(ServiceLifetime lifetime)
    : NotificationBehaviorNode<TNotification>(lifetime)
    where TNotification : INotification
    where TBehavior : class, INotificationBehavior<TNotification>
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    internal override Type BehaviorType => typeof(TBehavior);

    /// <summary>Gets the behavior for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The behavior.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected static TBehavior Resolve(IServiceProvider services) => services.GetRequiredService<TBehavior>();
}

/// <summary>One handler of a notification, with the behaviors in front of it.</summary>
internal readonly record struct Listener<TNotification>(NotificationNode<TNotification> First, bool AllSingleton, Type Handler)
    where TNotification : INotification;

/// <summary>Builds the pipeline of one handler. Modules add one for each handler.</summary>
internal delegate Listener<TNotification> ListenerFactory<TNotification>(IReadOnlyList<BehaviorRegistration> behaviors)
    where TNotification : INotification;

/// <summary>The row of a notification: all its handlers, and how they run.</summary>
internal sealed class NotificationEntry<TNotification>(PublishStrategy strategy, List<ListenerFactory<TNotification>> factories, BehaviorRegistration[] behaviors, bool isRoot)
    : DispatchEntry(typeof(TNotification), "notification")
    where TNotification : INotification
{
    private Listener<TNotification>[]? _listeners;

    // Only for the sequential strategy, whose cost matters most: the first steps of all handlers.
    private NotificationNode<TNotification>[]? _sequential;

    public PublishStrategy Strategy => strategy;

    /// <summary>The handlers that the modules have added so far. Only used while the application is set up.</summary>
    public List<ListenerFactory<TNotification>> Factories => factories;

    public override bool IsNotification => true;

    public override IReadOnlyList<NotificationListener> Listeners() => Array.ConvertAll(Volatile.Read(ref _listeners) ?? Build(), l => (NotificationListener)new SingleListener(this, l));

    public override DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot) => new NotificationEntry<TNotification>(strategy, factories, behaviors, isRoot);

    [DebuggerStepThrough, StackTraceHidden]
    public override ValueTask PublishObject(IServiceProvider services, object notification, CancellationToken cancellationToken)
    {
        // The row was found by the exact type of the object, so the cast needs no check. A checked cast to a type parameter is slow.
        var typed = typeof(TNotification).IsValueType ? (TNotification)notification : Unsafe.As<object, TNotification>(ref notification);
        return Publish(services, typed, cancellationToken);
    }

    // Allocates nothing as long as the handlers complete synchronously.
    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask Publish(IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        var steps = Volatile.Read(ref _sequential);
        if (steps is null)
        {
            return Other(services, notification, cancellationToken);
        }

        return steps.Length == 1 ? steps[0].Invoke(services, notification, cancellationToken) : InOrder(steps, services, notification, cancellationToken);
    }

    // The same as the end of Publish, for the first call only.
    [DebuggerStepThrough, StackTraceHidden]
    private static ValueTask Run(NotificationNode<TNotification>[] steps, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
        => steps.Length == 1 ? steps[0].Invoke(services, notification, cancellationToken) : InOrder(steps, services, notification, cancellationToken);

    [DebuggerStepThrough, StackTraceHidden]
    private static ValueTask InOrder(NotificationNode<TNotification>[] steps, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        // The first handlers have calls of their own: the JIT can call a handler directly only from a place that sees mostly the same one.
        var last = steps.Length - 1;
        var first = steps[0].Invoke(services, notification, cancellationToken);
        if (!first.IsCompletedSuccessfully)
        {
            return Rest(first, 1, steps, services, notification, cancellationToken);
        }

        first.GetAwaiter().GetResult(); // a pooled source may be behind the task

        if (last > 1)
        {
            var task = steps[1].Invoke(services, notification, cancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                return Rest(task, 2, steps, services, notification, cancellationToken);
            }

            task.GetAwaiter().GetResult(); // a pooled source may be behind the task
        }

        if (last > 2)
        {
            var task = steps[2].Invoke(services, notification, cancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                return Rest(task, 3, steps, services, notification, cancellationToken);
            }

            task.GetAwaiter().GetResult(); // a pooled source may be behind the task
        }

        if (last > 3)
        {
            var task = steps[3].Invoke(services, notification, cancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                return Rest(task, 4, steps, services, notification, cancellationToken);
            }

            task.GetAwaiter().GetResult(); // a pooled source may be behind the task
        }

        for (var i = 4; i < last; i++)
        {
            var task = steps[i].Invoke(services, notification, cancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                return Rest(task, i + 1, steps, services, notification, cancellationToken);
            }

            task.GetAwaiter().GetResult();
        }

        return steps[last].Invoke(services, notification, cancellationToken);
    }

    private static async ValueTask Rest(ValueTask current, int next, NotificationNode<TNotification>[] steps, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        await current.ConfigureAwait(false);
        for (var i = next; i < steps.Length; i++)
        {
            await steps[i].Invoke(services, notification, cancellationToken).ConfigureAwait(false);
        }
    }

    [DebuggerStepThrough, StackTraceHidden]
    private ValueTask Other(IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        var listeners = Volatile.Read(ref _listeners) ?? Build();
        return strategy switch
        {
            // Another thread may have stored the listeners and not yet the steps, so this must not go back to Publish and look again.
            PublishStrategy.Sequential => Run(StepsOf(listeners), services, notification, cancellationToken),
            PublishStrategy.SequentialContinueOnError => ContinueOnError(listeners, services, notification, cancellationToken),
            PublishStrategy.Parallel => Parallel(listeners, services, notification, cancellationToken),
            _ => services.GetRequiredService<BackgroundQueue>().Enqueue(new Work(this, listeners, notification, Telemetry.CurrentContext), cancellationToken),
        };
    }

    private static async ValueTask ContinueOnError(Listener<TNotification>[] listeners, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        List<Exception>? errors = null;
        foreach (var listener in listeners)
        {
            try
            {
                await listener.First.Invoke(services, notification, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!IsCancellation(e, cancellationToken))
            {
                (errors ??= []).Add(e);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }

    private static async ValueTask Parallel(Listener<TNotification>[] listeners, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        var tasks = new Task[listeners.Length];
        for (var i = 0; i < listeners.Length; i++)
        {
            tasks[i] = InScope(listeners[i], services, notification, cancellationToken);
        }

        var all = Task.WhenAll(tasks);
        await all.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();
        if (!all.IsCompletedSuccessfully)
        {
            // A canceled task has no exception of its own.
            throw new AggregateException(tasks.Where(static t => !t.IsCompletedSuccessfully).SelectMany(static t => t.Exception?.InnerExceptions.AsEnumerable() ?? [new TaskCanceledException(t)]));
        }
    }

    /// <summary>Runs one handler in a scope of its own.</summary>
    private static async Task InScope(Listener<TNotification> listener, IServiceProvider services, TNotification notification, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        await listener.First.Invoke(scope.ServiceProvider, notification, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) => exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private Listener<TNotification>[] Build()
    {
        var listeners = factories.Select(f => f(behaviors)).ToArray();

        // The other two strategies create their own scopes.
        if (isRoot && strategy is (PublishStrategy.Sequential or PublishStrategy.SequentialContinueOnError) && !Array.TrueForAll(listeners, static l => l.AllSingleton))
        {
            ThrowNeedsScope();
        }

        listeners = Interlocked.CompareExchange(ref _listeners, listeners, null) ?? listeners;
        if (strategy == PublishStrategy.Sequential)
        {
            Volatile.Write(ref _sequential, StepsOf(listeners));
        }

        return listeners;
    }

    private static NotificationNode<TNotification>[] StepsOf(Listener<TNotification>[] listeners) => Array.ConvertAll(listeners, static l => l.First);

    private sealed class SingleListener(DispatchEntry entry, Listener<TNotification> listener) : NotificationListener(listener.Handler)
    {
        public override ValueTask Invoke(IServiceProvider services, object notification, ActivityContext origin, CancellationToken cancellationToken)
        {
            var typed = (TNotification)notification;
            return Telemetry.IsOn
                ? Telemetry.Trace("Handle", entry, () => listener.First.Invoke(services, typed, cancellationToken), cancellationToken, origin)
                : listener.First.Invoke(services, typed, cancellationToken);
        }
    }

    private sealed class Work(DispatchEntry entry, Listener<TNotification>[] listeners, TNotification notification, ActivityContext publisher) : BackgroundWork
    {
        public override async Task Run(IServiceProvider root, Action<Exception, Type, Type> onError, CancellationToken cancellationToken)
        {
            foreach (var listener in listeners)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Telemetry.IsOn)
                    {
                        await Telemetry.Trace("Handle", entry, () => new(InScope(listener, root, notification, cancellationToken)), cancellationToken, publisher).ConfigureAwait(false);
                    }
                    else
                    {
                        await InScope(listener, root, notification, cancellationToken).ConfigureAwait(false);
                    }
                }
#pragma warning disable CA1031 // Nobody waits for this work, so any exception must end here. It is logged.
                catch (Exception e)
#pragma warning restore CA1031
                {
                    onError(e, typeof(TNotification), listener.Handler);
                }
            }
        }
    }
}
