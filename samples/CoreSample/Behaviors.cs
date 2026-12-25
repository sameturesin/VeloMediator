using System.Diagnostics;
using VeloMediator;

namespace CoreSample;

internal sealed class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var response = await next.Invoke(request, cancellationToken);
        Console.WriteLine($"{typeof(TRequest).Name} took {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        return response;
    }
}

internal sealed class ConfirmationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var response = await next.Invoke(request, cancellationToken);
        Console.WriteLine($"{typeof(TRequest).Name} done");
        return response;
    }
}
