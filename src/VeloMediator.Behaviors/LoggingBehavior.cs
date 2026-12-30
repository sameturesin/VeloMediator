using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VeloMediator.Behaviors;

/// <summary>Settings of <see cref="LoggingBehavior{TRequest,TResponse}"/> and <see cref="StreamLoggingBehavior{TQuery,T}"/>.</summary>
public sealed class RequestLoggingOptions
{
    /// <summary>A request or a stream that takes at least this long is logged as a warning. The default is one second.</summary>
    public TimeSpan SlowThreshold { get; set; } = TimeSpan.FromSeconds(1);
}

/// <summary>The log category of <see cref="LoggingBehavior{TRequest,TResponse}"/> and <see cref="StreamLoggingBehavior{TQuery,T}"/>.</summary>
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
            var level = Outcome.LevelOf(failure);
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

/// <summary>
/// The same for stream queries: the name, the number of items, the outcome, and the time that the handler needed for the items. The time in
/// which the caller works with an item does not count. A caller that stops early is no error.
/// </summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
/// <param name="logger">The logger.</param>
/// <param name="options">The settings.</param>
public sealed partial class StreamLoggingBehavior<TQuery, T>(ILogger<RequestLog> logger, IOptions<RequestLoggingOptions> options) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    /// <inheritdoc />
    public async IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (count, elapsed, isLogged) = (0L, TimeSpan.Zero, false);
        IAsyncEnumerator<T>? items = null;
        try
        {
            while (true)
            {
                var start = Stopwatch.GetTimestamp();
                try
                {
                    items ??= next.Invoke(query, cancellationToken).GetAsyncEnumerator(cancellationToken);
                    if (!await items.MoveNextAsync().ConfigureAwait(false))
                    {
                        elapsed += Stopwatch.GetElapsedTime(start);
                        break;
                    }
                }
                catch (Exception e)
                {
                    LogError(e, count, elapsed + Stopwatch.GetElapsedTime(start), cancellationToken);
                    isLogged = true;
                    throw;
                }

                elapsed += Stopwatch.GetElapsedTime(start);
                count++;
                yield return items.Current;
            }

            isLogged = true;
            LogCompleted(logger, elapsed >= options.Value.SlowThreshold ? LogLevel.Warning : LogLevel.Information, RequestName<TQuery>.Short, count, elapsed.TotalMilliseconds);
        }
        finally
        {
            if (items is not null)
            {
                await items.DisposeAsync().ConfigureAwait(false);
            }

            if (!isLogged)
            {
                LogStopped(logger, RequestName<TQuery>.Short, count, elapsed.TotalMilliseconds);
            }
        }
    }

    private void LogError(Exception exception, long count, TimeSpan elapsed, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            LogStopped(logger, RequestName<TQuery>.Short, count, elapsed.TotalMilliseconds);
        }
        else if (exception is RequestFailedException { Failure: var failure })
        {
            var level = Outcome.LevelOf(failure);
            LogFailed(logger, level, RequestName<TQuery>.Short, failure.Kind, failure.Code, count, elapsed.TotalMilliseconds);
        }
        else
        {
            LogThrown(logger, RequestName<TQuery>.Short, exception.GetType().FullName, count, elapsed.TotalMilliseconds);
        }
    }

    [LoggerMessage(EventId = 6, Message = "{Request} returned {Count} items in {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogCompleted(ILogger logger, LogLevel level, string request, long count, double elapsedMilliseconds);

    [LoggerMessage(7, LogLevel.Information, "{Request} was stopped by the caller after {Count} items and {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogStopped(ILogger logger, string request, long count, double elapsedMilliseconds);

    [LoggerMessage(EventId = 8, Message = "{Request} failed with {Kind} ({Code}) after {Count} items and {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogFailed(ILogger logger, LogLevel level, string request, FailureKind kind, string code, long count, double elapsedMilliseconds);

    [LoggerMessage(9, LogLevel.Error, "{Request} threw {ExceptionType} after {Count} items and {ElapsedMilliseconds:0.0} ms")]
    private static partial void LogThrown(ILogger logger, string request, string? exceptionType, long count, double elapsedMilliseconds);
}

internal static class Outcome
{
    public static Failure? FailureOf<TResponse>(TResponse response) => response is IHasFailure outcome ? outcome.Failure : null;

    /// <summary>Wrong input is part of a normal day; a missing database is not.</summary>
    public static LogLevel LevelOf(Failure failure) => failure.Kind is FailureKind.Unexpected or FailureKind.Unavailable ? LogLevel.Warning : LogLevel.Information;
}
