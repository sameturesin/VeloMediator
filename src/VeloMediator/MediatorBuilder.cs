using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VeloMediator.Internal;

namespace VeloMediator;

/// <summary>Collects the modules and behaviors of an application.</summary>
public sealed class MediatorBuilder
{
    private readonly IServiceCollection _services;
    private readonly HashSet<Type> _modules = [];
    private readonly List<Action<IReadOnlyList<BehaviorRegistration>>> _checks = [];
    private HashSet<(Type Notification, Type Handler)>? _genericListeners;

    internal MediatorBuilder(IServiceCollection services) => _services = services;

    internal readonly Dictionary<Type, DispatchEntry> Messages = [];

    internal BackgroundOptions BackgroundOptions { get; } = new();

    internal bool UsesBackground;

    internal readonly List<BehaviorRegistration> Behaviors = [];

    /// <summary>Adds the handlers of a project. Adding the same module again has no effect.</summary>
    /// <typeparam name="TModule">The class marked with <see cref="MediatorModuleAttribute"/>.</typeparam>
    /// <returns>This builder.</returns>
    public MediatorBuilder AddModule<TModule>()
        where TModule : IMediatorModule
    {
        if (_modules.Add(typeof(TModule)))
        {
            TModule.Register(this);
        }

        return this;
    }

    /// <summary>
    /// Adds a behavior for every message that it can handle: an <see cref="IPipelineBehavior{TRequest,TResponse}"/> for requests, an
    /// <see cref="IStreamBehavior{TQuery,T}"/> for stream queries, an <see cref="INotificationBehavior{TNotification}"/> for notifications.
    /// Its generic constraints limit it further. The first behavior added is the outermost.
    /// </summary>
    /// <param name="behaviorType">
    /// The type as a literal, for example <c>typeof(LoggingBehavior&lt;,&gt;)</c>. The generator must see it, so a variable does not work.
    /// A behavior for a single request is a class that is not generic.
    /// </param>
    /// <param name="lifetime">
    /// The lifetime of the behavior. A transient behavior may use scoped services such as a <c>DbContext</c>. It is the default because
    /// it is cheaper than a scoped one, and a behavior should not keep state between requests.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="MediatorConfigurationException">The behavior was already added, or the generator did not see it.</exception>
    public MediatorBuilder AddBehavior(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type behaviorType,
        ServiceLifetime lifetime = ServiceLifetime.Transient)
    {
        ArgumentNullException.ThrowIfNull(behaviorType);
        if (!BehaviorCatalog.Contains(behaviorType))
        {
            throw new MediatorConfigurationException(
                $"The VeloMediator generator did not see the behavior '{behaviorType}'. Pass a typeof(...) literal to AddBehavior, and make sure the generator runs in this project.");
        }

        foreach (var added in Behaviors)
        {
            if (added.Behavior == behaviorType)
            {
                throw new MediatorConfigurationException($"The behavior '{behaviorType}' was already added.");
            }
        }

        _services.TryAdd(new ServiceDescriptor(behaviorType, behaviorType, lifetime));
        Behaviors.Add(new(behaviorType, lifetime));
        return this;
    }

    /// <summary>Changes the queue of notifications with <see cref="PublishStrategy.Background"/>.</summary>
    /// <param name="configure">Changes the options.</param>
    /// <returns>This builder.</returns>
    public MediatorBuilder ConfigureBackground(Action<BackgroundOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(BackgroundOptions);
        return this;
    }

    /// <summary>Called by generated code.</summary>
    /// <typeparam name="TRequest">The request.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="lifetime">The lifetime of the handler.</param>
    /// <param name="createNode">Creates the pipeline step that calls the handler.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddRequest<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime, Func<HandlerNode<TRequest, TResponse, THandler>> createNode)
        where TRequest : IRequest<TResponse>
        where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>("request", lifetime, createNode, static (closer, l) => closer.CloseRequest<TRequest, TResponse>(l));

    /// <summary>Called by generated code.</summary>
    /// <typeparam name="TRequest">The command.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="lifetime">The lifetime of the handler.</param>
    /// <param name="createNode">Creates the pipeline step that calls the handler.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddCommand<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime, Func<HandlerNode<TRequest, TResponse, THandler>> createNode)
        where TRequest : ICommand<TResponse>
        where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>("command", lifetime, createNode, static (closer, l) => closer.CloseCommand<TRequest, TResponse>(l));

    /// <summary>Called by generated code.</summary>
    /// <typeparam name="TRequest">The query.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="lifetime">The lifetime of the handler.</param>
    /// <param name="createNode">Creates the pipeline step that calls the handler.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddQuery<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime, Func<HandlerNode<TRequest, TResponse, THandler>> createNode)
        where TRequest : IQuery<TResponse>
        where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>("query", lifetime, createNode, static (closer, l) => closer.CloseQuery<TRequest, TResponse>(l));

    /// <summary>Called by generated code.</summary>
    /// <typeparam name="TQuery">The stream query.</typeparam>
    /// <typeparam name="T">The items.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="lifetime">The lifetime of the handler.</param>
    /// <param name="createNode">Creates the pipeline step that calls the handler.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddStream<TQuery, T, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime, Func<StreamHandlerNode<TQuery, T, THandler>> createNode)
        where TQuery : IStreamQuery<T>
        where THandler : class, IStreamQueryHandler<TQuery, T>
    {
        AddMessage(typeof(TQuery), new StreamEntry<T>(typeof(TQuery), CreatePipeline, [], isRoot: false));
        AddHandler(typeof(THandler), lifetime);
        AddCheck(typeof(TQuery).IsValueType || typeof(T).IsValueType, CreateNodes);

        (StreamNode<T> First, bool AllSingleton) CreatePipeline(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            StreamNode<TQuery, T> first = createNode();
            var nodes = CreateNodes(behaviors);
            for (var i = nodes.Count - 1; i >= 0; i--)
            {
                nodes[i].NextNode = first;
                first = nodes[i];
            }

            return (first, lifetime == ServiceLifetime.Singleton && nodes.TrueForAll(static n => n.Lifetime == ServiceLifetime.Singleton));
        }

        List<StreamBehaviorNode<TQuery, T>> CreateNodes(IReadOnlyList<BehaviorRegistration> behaviors)
            => Close(behaviors, BehaviorTarget.Stream, typeof(TQuery), static (closer, l) => closer.CloseStream<TQuery, T>(l));
    }

    /// <summary>Called by generated code, once for each handler.</summary>
    /// <typeparam name="TNotification">The notification.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="lifetime">The lifetime of the handler.</param>
    /// <param name="strategy">How the handlers of the notification run.</param>
    /// <param name="createNode">Creates the pipeline step that calls the handler.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddNotification<TNotification, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime, PublishStrategy strategy, Func<NotificationHandlerNode<TNotification, THandler>> createNode)
        where TNotification : INotification
        where THandler : class, INotificationHandler<TNotification>
    {
        if (!Messages.TryGetValue(typeof(TNotification), out var entry))
        {
            entry = new NotificationEntry<TNotification>(strategy, [], [], isRoot: false);
            Messages.Add(typeof(TNotification), entry);
        }

        if (entry is not NotificationEntry<TNotification> notifications)
        {
            throw new MediatorConfigurationException($"'{typeof(TNotification)}' is both a request and a notification. Use two types.");
        }

        // Two modules may register the same generic handler for the same type, each without knowing about the other.
        if (typeof(THandler).IsGenericType && !(_genericListeners ??= []).Add((typeof(TNotification), typeof(THandler))))
        {
            return;
        }

        notifications.Factories.Add(CreateListener);
        UsesBackground |= strategy == PublishStrategy.Background;
        AddHandler(typeof(THandler), lifetime);
        AddCheck(typeof(TNotification).IsValueType, CreateNodes);

        Listener<TNotification> CreateListener(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            var handler = createNode();
            handler.IsSingleton = lifetime == ServiceLifetime.Singleton;
            NotificationNode<TNotification> first = handler;
            var nodes = CreateNodes(behaviors);
            for (var i = nodes.Count - 1; i >= 0; i--)
            {
                nodes[i].NextNode = first;
                first = nodes[i];
            }

            return new(first, handler.IsSingleton && nodes.TrueForAll(static n => n.Lifetime == ServiceLifetime.Singleton), typeof(THandler));
        }

        List<NotificationBehaviorNode<TNotification>> CreateNodes(IReadOnlyList<BehaviorRegistration> behaviors)
            => Close(behaviors, BehaviorTarget.Notification, typeof(TNotification), static (closer, l) => closer.CloseNotification<TNotification>(l));
    }

    internal void Complete()
    {
        // Behaviors with constraints of their own are closed here once, so that a missing decision fails at startup and not on the
        // first send. The usual behaviors cannot fail and are closed when they are needed.
        var decided = Behaviors.FindAll(static b => !BehaviorCatalog.TryGetCloser(b.Behavior, out _));
        foreach (var check in _checks)
        {
            check(decided);
        }
    }

    private void Add<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        string kind,
        ServiceLifetime lifetime,
        Func<HandlerNode<TRequest, TResponse, THandler>> createNode,
        Func<BehaviorCloser, ServiceLifetime, BehaviorNode<TRequest, TResponse>?> close)
        where TRequest : IRequest<TResponse>
        where THandler : class, IRequestHandler<TRequest, TResponse>
    {
        var singleton = lifetime == ServiceLifetime.Singleton;
        AddMessage(typeof(TRequest), new DispatchEntry<TResponse>(typeof(TRequest), kind, CreatePipeline, [], isRoot: false));
        AddHandler(typeof(THandler), lifetime);
        AddCheck(typeof(TResponse).IsValueType || typeof(TRequest).IsValueType, CreateNodes);

        (PipelineNode<TResponse> First, bool AllSingleton) CreatePipeline(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            var handler = createNode();
            handler.IsSingleton = singleton;
            PipelineNode<TRequest, TResponse> first = handler;
            var nodes = CreateNodes(behaviors);
            for (var i = nodes.Count - 1; i >= 0; i--)
            {
                nodes[i].NextNode = first;
                first = nodes[i];
            }

            return (first, singleton && nodes.TrueForAll(static n => n.Lifetime == ServiceLifetime.Singleton));
        }

        List<BehaviorNode<TRequest, TResponse>> CreateNodes(IReadOnlyList<BehaviorRegistration> behaviors)
            => Close(behaviors, BehaviorTarget.Request, typeof(TRequest), close);
    }

    private void AddMessage(Type message, DispatchEntry entry)
    {
        if (!Messages.TryAdd(message, entry))
        {
            throw new MediatorConfigurationException($"More than one handler is registered for '{message}'.");
        }
    }

    // TryAdd: one handler class may handle several messages, and an application may register the class itself first.
    private void AddHandler([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type handler, ServiceLifetime lifetime)
        => _services.TryAdd(new ServiceDescriptor(handler, handler, lifetime));

    private void AddCheck(bool hasValueType, Func<IReadOnlyList<BehaviorRegistration>, IReadOnlyList<IBehaviorNode>> createNodes)
        => _checks.Add(decided =>
        {
            var behaviors = hasValueType ? Behaviors : decided;
            if (behaviors.Count == 0)
            {
                return;
            }

            foreach (var node in createNodes(behaviors))
            {
                // The container refuses to close an open generic over a value type when dynamic code is unavailable (native AOT), so
                // such a closed type needs its own registration. All others use the open one (ADR 0002).
                if (Array.Exists(node.BehaviorType.GenericTypeArguments, static t => t.IsValueType))
                {
                    _services.Add(new ServiceDescriptor(node.BehaviorType, node.BehaviorType, node.Lifetime));
                }
            }
        });

    /// <summary>Closes all behaviors that apply to a message, in their order.</summary>
    private static List<TNode> Close<TNode>(IReadOnlyList<BehaviorRegistration> behaviors, BehaviorTarget target, Type message, Func<BehaviorCloser, ServiceLifetime, TNode?> close)
        where TNode : class
    {
        var nodes = new List<TNode>(behaviors.Count);
        foreach (var behavior in behaviors)
        {
            var node = BehaviorCatalog.TryGetCloser(behavior.Behavior, out var closer)
                ? close(closer, behavior.Lifetime)
                : (TNode?)BehaviorCatalog.CloseExplicit(behavior.Behavior, target, message, behavior.Lifetime);
            if (node is not null)
            {
                nodes.Add(node);
            }
        }

        return nodes;
    }
}
