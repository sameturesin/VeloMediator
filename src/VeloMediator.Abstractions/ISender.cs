namespace VeloMediator;

/// <summary>Sends requests to their handlers. Inject it where a request is sent; replace it with a fake in unit tests.</summary>
public interface ISender
{
    /// <summary>Sends a request to its handler.</summary>
    /// <typeparam name="TResponse">The type of the response.</typeparam>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Signals that the response is no longer needed.</param>
    /// <returns>The response of the handler.</returns>
    ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);

    /// <summary>Sends a request whose type is known only at run time.</summary>
    /// <param name="request">An object that implements <see cref="IRequest{TResponse}"/>.</param>
    /// <param name="cancellationToken">Signals that the response is no longer needed.</param>
    /// <returns>The response of the handler. A value type is boxed.</returns>
    ValueTask<object?> Send(object request, CancellationToken cancellationToken = default);
}
