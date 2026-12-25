using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

/// <summary>A pipeline seen by a caller that knows the response type only. Infrastructure of the VeloMediator runtime.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class PipelineNode
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The response.</returns>
    public abstract ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken);
}

/// <summary>A pipeline seen by a caller that knows the response type only. Infrastructure of the VeloMediator runtime.</summary>
/// <typeparam name="TResponse">The type of the response.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class PipelineNode<TResponse> : PipelineNode
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The response.</returns>
    public abstract ValueTask<TResponse> InvokeRequest(IServiceProvider services, IRequest<TResponse> request, CancellationToken cancellationToken);

    /// <summary>Creates a failed response.</summary>
    /// <param name="failure">Why the request failed.</param>
    /// <returns>The response.</returns>
    /// <exception cref="RequestFailedException">The response type has no form for a failure.</exception>
    public virtual TResponse Fail(Failure failure) => throw new RequestFailedException(failure);

    /// <inheritdoc />
    [DebuggerStepThrough, StackTraceHidden]
    public sealed override async ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken)
        => await InvokeRequest(services, (IRequest<TResponse>)request, cancellationToken).ConfigureAwait(false);
}

/// <summary>One step of a pipeline. Infrastructure of the VeloMediator runtime; not meant to be implemented by applications.</summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class PipelineNode<TRequest, TResponse> : PipelineNode<TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The response.</returns>
    public abstract ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken cancellationToken);

    /// <inheritdoc />
    [DebuggerStepThrough, StackTraceHidden]
    public override ValueTask<TResponse> InvokeRequest(IServiceProvider services, IRequest<TResponse> request, CancellationToken cancellationToken)
        => Invoke(services, (TRequest)request, cancellationToken);
}
