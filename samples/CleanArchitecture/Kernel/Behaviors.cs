using System.Diagnostics;
using Microsoft.Extensions.Logging;
using VeloMediator;

namespace Shop.Kernel;

/// <summary>A message that can check itself.</summary>
public interface IValidatable
{
    IEnumerable<FailureDetail> Validate();
}

/// <summary>Logs the name and the time of each request, never its content.</summary>
public sealed partial class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var response = await next.Invoke(request, cancellationToken);
        LogHandled(typeof(TRequest).Name, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return response;
    }

    [LoggerMessage(1, LogLevel.Information, "{Request} took {Milliseconds} ms")]
    private partial void LogHandled(string request, double milliseconds);
}

/// <summary>An invalid request never reaches its handler. Works for every response type, because Fail knows how to build it.</summary>
public sealed class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        FailureDetail[] problems = request is IValidatable validatable ? [.. validatable.Validate()] : [];
        return problems.Length == 0
            ? next.Invoke(request, cancellationToken)
            : new(next.Fail(new Failure(FailureKind.Validation, "invalid", "The request is not valid.", problems)));
    }
}
