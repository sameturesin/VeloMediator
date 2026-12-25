using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>The last step of a stream pipeline. Infrastructure for generated code.</summary>
/// <typeparam name="TQuery">The query.</typeparam>
/// <typeparam name="T">The items.</typeparam>
/// <typeparam name="THandler">The handler.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class StreamHandlerNode<TQuery, T, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler> : StreamNode<TQuery, T>
    where TQuery : IStreamQuery<T>
    where THandler : class, IStreamQueryHandler<TQuery, T>
{
    /// <summary>Gets the handler for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The handler.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected static THandler Resolve(IServiceProvider services) => services.GetRequiredService<THandler>();
}

/// <summary>The step of a stream pipeline that runs a behavior. Infrastructure for generated code.</summary>
/// <typeparam name="TQuery">The query.</typeparam>
/// <typeparam name="T">The items.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class StreamBehaviorNode<TQuery, T> : StreamNode<TQuery, T>, IBehaviorNode
    where TQuery : IStreamQuery<T>
{
    private protected StreamBehaviorNode(ServiceLifetime lifetime) => Lifetime = lifetime;

    internal StreamNode<TQuery, T> NextNode { get; set; } = null!;

    internal ServiceLifetime Lifetime { get; }

    ServiceLifetime IBehaviorNode.Lifetime => Lifetime;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    Type IBehaviorNode.BehaviorType => BehaviorType;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    internal abstract Type BehaviorType { get; }

    /// <summary>The steps after this one.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The rest of the pipeline.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected StreamPipeline<TQuery, T> Next(IServiceProvider services) => new(NextNode, services);
}

/// <summary>The step of a stream pipeline that runs a behavior of a known type. Infrastructure for generated code.</summary>
/// <typeparam name="TQuery">The query.</typeparam>
/// <typeparam name="T">The items.</typeparam>
/// <typeparam name="TBehavior">The closed behavior.</typeparam>
/// <param name="lifetime">The lifetime of the behavior.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class StreamBehaviorNode<TQuery, T, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(ServiceLifetime lifetime)
    : StreamBehaviorNode<TQuery, T>(lifetime)
    where TQuery : IStreamQuery<T>
    where TBehavior : class, IStreamBehavior<TQuery, T>
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    internal override Type BehaviorType => typeof(TBehavior);

    /// <summary>Gets the behavior for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The behavior.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected static TBehavior Resolve(IServiceProvider services) => services.GetRequiredService<TBehavior>();
}

/// <summary>The row of a stream query.</summary>
internal sealed class StreamEntry<T>(Type query, Func<IReadOnlyList<BehaviorRegistration>, (StreamNode<T> First, bool AllSingleton)> build, BehaviorRegistration[] behaviors, bool isRoot)
    : DispatchEntry(query, "stream")
{
    private StreamNode<T>? _first;

    /// <summary>The first step. Two threads may build it at the same time; both results are equal and one is kept.</summary>
    public StreamNode<T> First
    {
        [DebuggerStepThrough, StackTraceHidden]
        get => Volatile.Read(ref _first) ?? Build();
    }

    public override DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot) => new StreamEntry<T>(Message, build, behaviors, isRoot);

    private StreamNode<T> Build()
    {
        var (first, allSingleton) = build(behaviors);
        if (isRoot && !allSingleton)
        {
            ThrowNeedsScope();
        }

        return Interlocked.CompareExchange(ref _first, first, null) ?? first;
    }
}
