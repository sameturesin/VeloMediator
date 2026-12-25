using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

// TResponse is deliberately invariant: with a covariant TResponse, Send<object>(IRequest<string>) would compile
// and then miss the dispatcher at run time.
public interface IRequest<TResponse>;
public interface ICommand<TResponse> : IRequest<TResponse>;
public interface IQuery<TResponse> : IRequest<TResponse>;

public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    ValueTask<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}

public interface IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken);
}

public interface ISender
{
    ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
}

/// <summary>The rest of the pipeline. A small immutable value, so it can be invoked more than once (retries).</summary>
public readonly struct RequestPipeline<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    // Two references, 16 bytes: small enough to travel in registers, and no index or bounds check is needed.
    private readonly PipelineNode<TRequest, TResponse> _node;
    private readonly IServiceProvider _services;

    internal RequestPipeline(PipelineNode<TRequest, TResponse> node, IServiceProvider services) => (_node, _services) = (node, services);

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<TResponse> Invoke(TRequest request, CancellationToken cancellationToken) => _node.Invoke(_services, request, cancellationToken);

    /// <summary>Lets a unit test call a behavior without a container.</summary>
    public static RequestPipeline<TRequest, TResponse> From(Func<TRequest, CancellationToken, ValueTask<TResponse>> next) => new(new DelegateNode(next), null!);

    private sealed class DelegateNode(Func<TRequest, CancellationToken, ValueTask<TResponse>> next) : PipelineNode<TRequest, TResponse>
    {
        internal override ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken ct) => next(request, ct);
    }
}

/// <summary>One step of a pipeline. Nodes are created once for each message and provider; they never hold a scoped object.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class PipelineNode<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    internal abstract ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken ct);
}

public enum RequestKind { Request, Command, Query }

public interface IMediatorModule
{
    static abstract void Register(MediatorBuilder builder);
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class MediatorModuleAttribute : Attribute;

/// <summary>Lets a module close a behavior over its own messages, including internal ones. Order and activation stay with the host.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class ModuleBehaviorAttribute(Type behaviorType) : Attribute { public Type BehaviorType => behaviorType; }

[AttributeUsage(AttributeTargets.Class)]
public sealed class HandlerLifetimeAttribute(Microsoft.Extensions.DependencyInjection.ServiceLifetime lifetime) : Attribute
{ public Microsoft.Extensions.DependencyInjection.ServiceLifetime Lifetime => lifetime; }

// Emitted by the generator, read by the generator of a referencing host. Never read at run time.
[AttributeUsage(AttributeTargets.Assembly), EditorBrowsable(EditorBrowsableState.Never)]
public sealed class MediatorManifestAttribute(Type module) : Attribute { public Type Module => module; }

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true), EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ManifestRequestAttribute(Type request, Type response, RequestKind kind) : Attribute
{ public Type Request => request; public Type Response => response; public RequestKind Kind => kind; }

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true), EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ManifestBehaviorAttribute(Type behavior) : Attribute { public Type Behavior => behavior; }

public class MediatorConfigurationException(string message) : InvalidOperationException(message);
