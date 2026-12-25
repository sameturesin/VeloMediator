namespace VeloMediator;

/// <summary>Runs around the handler of a request. Behaviors run in the order in which they were added, the first one outermost.</summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <remarks>Add constraints to the type parameters to limit the messages that the behavior applies to.</remarks>
public interface IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>Runs the behavior.</summary>
    /// <param name="request">The request.</param>
    /// <param name="next">The rest of the pipeline. Leave it uninvoked to answer early; invoke it again to retry.</param>
    /// <param name="cancellationToken">Signals that the caller no longer needs the response.</param>
    /// <returns>The response.</returns>
    ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken);
}
