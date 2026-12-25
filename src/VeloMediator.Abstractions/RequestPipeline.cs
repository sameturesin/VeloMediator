using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

/// <summary>The rest of a request's pipeline: the behaviors that follow, then the handler.</summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <remarks>An immutable value. Invoking it more than once runs the rest of the pipeline again.</remarks>
public readonly struct RequestPipeline<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    // Two references: small enough to travel in registers, so the pipeline itself never allocates (ADR 0003).
    private readonly PipelineNode<TRequest, TResponse> _node;
    private readonly IServiceProvider _services;

    /// <summary>Used by the VeloMediator runtime. In a unit test use <see cref="From"/>.</summary>
    /// <param name="node">The next step.</param>
    /// <param name="services">The provider of the current scope.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public RequestPipeline(PipelineNode<TRequest, TResponse> node, IServiceProvider services) => (_node, _services) = (node, services);

    /// <summary>Runs the rest of the pipeline.</summary>
    /// <param name="request">The request to pass on.</param>
    /// <param name="cancellationToken">The token to pass on.</param>
    /// <returns>The response.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<TResponse> Invoke(TRequest request, CancellationToken cancellationToken) => _node.Invoke(_services, request, cancellationToken);

    /// <summary>
    /// Answers with a failure instead of running the rest of the pipeline: <c>return next.Fail(failure);</c>. The response type creates
    /// it when it implements <see cref="IFailureResult{TSelf}"/>.
    /// </summary>
    /// <param name="failure">Why the request failed.</param>
    /// <returns>The failed response.</returns>
    /// <exception cref="RequestFailedException">The response type does not implement <see cref="IFailureResult{TSelf}"/>.</exception>
    public TResponse Fail(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return _node.Fail(failure);
    }

    /// <summary>Creates a pipeline from a delegate, so that a unit test can call a behavior without a container.</summary>
    /// <param name="next">What to run in place of the rest of the pipeline.</param>
    /// <param name="fail">What <see cref="Fail"/> returns, usually <c>Result.FromFailure</c>. Without it, <see cref="Fail"/> throws.</param>
    /// <returns>A pipeline that calls <paramref name="next"/>.</returns>
#pragma warning disable CA1000 // The type arguments are always known where a behavior is tested.
    public static RequestPipeline<TRequest, TResponse> From(Func<TRequest, CancellationToken, ValueTask<TResponse>> next, Func<Failure, TResponse>? fail = null)
#pragma warning restore CA1000
    {
        ArgumentNullException.ThrowIfNull(next);
        return new(new DelegateNode(next, fail), EmptyServices.Instance);
    }

    private sealed class DelegateNode(Func<TRequest, CancellationToken, ValueTask<TResponse>> next, Func<Failure, TResponse>? fail) : PipelineNode<TRequest, TResponse>
    {
        public override ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken cancellationToken) => next(request, cancellationToken);
        public override TResponse Fail(Failure failure) => fail is null ? base.Fail(failure) : fail(failure);
    }
}

internal sealed class EmptyServices : IServiceProvider
{
    public static readonly EmptyServices Instance = new();
    public object? GetService(Type serviceType) => null;
}
