using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VeloMediator.Behaviors;

/// <summary>Settings of <see cref="LoggingBehavior{TRequest,TResponse}"/>.</summary>
public sealed class RequestLoggingOptions
{
    /// <summary>A request that takes at least this long is logged as a warning. The default is one second.</summary>
    public TimeSpan SlowThreshold { get; set; } = TimeSpan.FromSeconds(1);
}

/// <summary>The log category of <see cref="LoggingBehavior{TRequest,TResponse}"/>.</summary>
public sealed class RequestLog
{
    private RequestLog()
    {
    }
}

/// <summary>
/// Logs the name, the duration and the outcome of each request. The content of messages and the text of exceptions are never logged:
/// they may hold personal data. Add it first, so that it sees everything.
/// </summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="logger">The logger.</param>
/// <param name="options">The settings.</param>
public sealed partial class LoggingBehavior<TRequest, TResponse>(ILogger<RequestLog> logger, IOptions<RequestLoggingOptions> options) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <inheritdoc />
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            var response = await next.Invoke(request, cancellationToken).ConfigureAwait(false);
            LogOutcome(Outcome.FailureOf(response), Stopwatch.GetElapsedTime(start));
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogCanceled(logger, RequestName<TRequest>.Short, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }
        catch (RequestFailedException e)
        {
            // How a behavior fails a request whose response type cannot hold a failure.
            LogOutcome(e.Failure, Stopwatch.GetElapsedTime(start));
            throw;
        }
        catch (Exception e)
        {
            LogThrown(logger, RequestName<TRequest>.Short, e.GetType().FullName, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }
    }

    private void LogOutcome(Failure? failure, TimeSpan elapsed)
    {
        if (failure is not null)
        {
            // Wrong input is part of a normal day; a missing database is not.
            var level = failure.Kind is FailureKind.Unexpected or FailureKind.Unavailable ? LogLevel.Warning : LogLevel.Information;
            LogFailed(logger, level, RequestName<TRequest>.Short, failure.Kind, failure.Code, elapsed.TotalMilliseconds);
        }
        else if (elapsed >= options.Value.SlowThreshold)
        {
            LogSlow(logger, RequestName<TRequest>.Short, elapsed.TotalMilliseconds);
        }
        else
        {
            LogSucceeded(logger, RequestName<TRequest>.Short, elapsed.TotalMilliseconds);
        }
    }

    [LoggerMessage(1, LogLevel.Information, "{Request} succeeded in {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogSucceeded(ILogger logger, string request, double elapsedMilliseconds);

    [LoggerMessage(2, LogLevel.Warning, "{Request} succeeded, but was slow: {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogSlow(ILogger logger, string request, double elapsedMilliseconds);

    [LoggerMessage(EventId = 3, Message = "{Request} failed with {Kind} ({Code}) in {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogFailed(ILogger logger, LogLevel level, string request, FailureKind kind, string code, double elapsedMilliseconds);

    [LoggerMessage(4, LogLevel.Information, "{Request} was canceled after {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogCanceled(ILogger logger, string request, double elapsedMilliseconds);

    [LoggerMessage(5, LogLevel.Error, "{Request} threw {ExceptionType} after {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogThrown(ILogger logger, string request, string? exceptionType, double elapsedMilliseconds);
}

internal static class Outcome
{
    public static Failure? FailureOf<TResponse>(TResponse response) => response is IHasFailure outcome ? outcome.Failure : null;
}
