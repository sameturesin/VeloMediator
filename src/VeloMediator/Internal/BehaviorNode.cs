using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>The pipeline step that runs a behavior. Infrastructure for generated code.</summary>
/// <typeparam name="TRequest">The request.</typeparam>
/// <typeparam name="TResponse">The response.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class BehaviorNode<TRequest, TResponse> : PipelineNode<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private protected BehaviorNode(ServiceLifetime lifetime) => Lifetime = lifetime;

    internal PipelineNode<TRequest, TResponse> NextNode { get; set; } = null!;

    internal ServiceLifetime Lifetime { get; }

    /// <summary>
    /// The container refuses to close an open generic over a value type when dynamic code is unavailable (native AOT), so such a closed
    /// type needs its own registration. All others use the open one (ADR 0002).
    /// </summary>
    internal abstract bool NeedsClosedRegistration { get; }

    internal abstract void Register(IServiceCollection services);

    /// <inheritdoc />
    public sealed override TResponse Fail(Failure failure) => NextNode.Fail(failure);

    /// <summary>The steps after this one.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The rest of the pipeline.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected RequestPipeline<TRequest, TResponse> Next(IServiceProvider services) => new(NextNode, services);
}

/// <summary>
/// The pipeline step that runs a behavior of a known type. The generator derives one class for each behavior, so that the behavior
/// is called directly and not through its interface (ADR 0004). Infrastructure for generated code.
/// </summary>
/// <typeparam name="TRequest">The request.</typeparam>
/// <typeparam name="TResponse">The response.</typeparam>
/// <typeparam name="TBehavior">The closed behavior.</typeparam>
/// <param name="lifetime">The lifetime of the behavior.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class BehaviorNode<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(ServiceLifetime lifetime)
    : BehaviorNode<TRequest, TResponse>(lifetime)
    where TRequest : IRequest<TResponse>
    where TBehavior : class, IPipelineBehavior<TRequest, TResponse>
{
    // Nodes belong to one provider. Only a singleton behavior is kept, and only after it was constructed successfully.
    private TBehavior? _singleton;

    internal override bool NeedsClosedRegistration => Array.Exists(typeof(TBehavior).GenericTypeArguments, static t => t.IsValueType);

    internal override void Register(IServiceCollection services) => services.Add(new ServiceDescriptor(typeof(TBehavior), typeof(TBehavior), Lifetime));

    /// <summary>Gets the behavior for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The behavior.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected TBehavior Resolve(IServiceProvider services) => _singleton ?? Get(services);

    [DebuggerStepThrough, StackTraceHidden]
    private TBehavior Get(IServiceProvider services)
    {
        var behavior = services.GetRequiredService<TBehavior>();
        if (Lifetime == ServiceLifetime.Singleton)
        {
            _singleton = behavior;
        }

        return behavior;
    }
}
