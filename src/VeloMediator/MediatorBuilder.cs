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
    private readonly List<Action> _closedRegistrations = [];

    internal MediatorBuilder(IServiceCollection services) => _services = services;

    internal Dictionary<Type, DispatchEntry> Requests { get; } = [];

    internal List<BehaviorRegistration> Behaviors { get; } = [];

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

    /// <summary>Adds a behavior for every request that satisfies its generic constraints. The first behavior added is the outermost.</summary>
    /// <param name="behaviorType">
    /// The open generic type as a literal, for example <c>typeof(LoggingBehavior&lt;,&gt;)</c>. The generator must see it, so a variable does not work.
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
                $"The VeloMediator generator did not see the behavior '{behaviorType}'. Pass an open generic typeof(...) literal to AddBehavior, and make sure the generator runs in this project.");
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
        => Add<TRequest, TResponse, THandler>(lifetime, createNode, static (closer, l) => closer.CloseRequest<TRequest, TResponse>(l));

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
        => Add<TRequest, TResponse, THandler>(lifetime, createNode, static (closer, l) => closer.CloseCommand<TRequest, TResponse>(l));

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
        => Add<TRequest, TResponse, THandler>(lifetime, createNode, static (closer, l) => closer.CloseQuery<TRequest, TResponse>(l));

    internal void Complete()
    {
        foreach (var register in _closedRegistrations)
        {
            register();
        }
    }

    private void Add<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        ServiceLifetime lifetime,
        Func<HandlerNode<TRequest, TResponse, THandler>> createNode,
        Func<BehaviorCloser, ServiceLifetime, BehaviorNode<TRequest, TResponse>?> close)
        where TRequest : IRequest<TResponse>
        where THandler : class, IRequestHandler<TRequest, TResponse>
    {
        // TryAdd: one handler class may handle several requests, and an application may register the class itself first.
        _services.TryAdd(new ServiceDescriptor(typeof(THandler), typeof(THandler), lifetime));

        var singleton = lifetime == ServiceLifetime.Singleton;
        if (!Requests.TryAdd(typeof(TRequest), new DispatchEntry<TResponse>(typeof(TRequest), CreatePipeline, [], isRoot: false)))
        {
            throw new MediatorConfigurationException($"More than one handler is registered for '{typeof(TRequest)}'.");
        }

        // The container refuses to close an open generic over a value type when dynamic code is unavailable (native AOT),
        // so those closed types are registered one by one. All others use the open registration (ADR 0002).
        if (typeof(TResponse).IsValueType || typeof(TRequest).IsValueType)
        {
            _closedRegistrations.Add(() =>
            {
                foreach (var node in CreateNodes(Behaviors))
                {
                    node.Register(_services);
                }
            });
        }

        (PipelineNode<TResponse> First, bool AllSingleton) CreatePipeline(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            var handler = createNode();
            handler.IsSingleton = singleton;
            PipelineNode<TRequest, TResponse> first = handler;
            var nodes = CreateNodes(behaviors);
            for (var i = nodes.Length - 1; i >= 0; i--)
            {
                nodes[i].NextNode = first;
                first = nodes[i];
            }

            return (first, singleton && Array.TrueForAll(nodes, static n => n.Lifetime == ServiceLifetime.Singleton));
        }

        BehaviorNode<TRequest, TResponse>[] CreateNodes(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            var nodes = new List<BehaviorNode<TRequest, TResponse>>(behaviors.Count);
            foreach (var behavior in behaviors)
            {
                var node = BehaviorCatalog.TryGetCloser(behavior.Behavior, out var closer)
                    ? close(closer, behavior.Lifetime)
                    : BehaviorCatalog.CloseExplicit<TRequest, TResponse>(behavior.Behavior, behavior.Lifetime);
                if (node is not null)
                {
                    nodes.Add(node);
                }
            }

            return [.. nodes];
        }
    }
}
