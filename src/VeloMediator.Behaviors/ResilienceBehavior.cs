using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Registry;
using Polly.Retry;
using Polly.Timeout;

namespace VeloMediator.Behaviors;

/// <summary>Settings of <see cref="ResilienceBehavior{TRequest,TResponse}"/>. <see cref="ResilienceAttribute"/> changes them for one request.</summary>
public sealed class RequestResilienceOptions
{
    /// <summary>The time limit for a request with all its retries. The default is 30 seconds. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> turns it off.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a stream query may need for its next item. The default is 30 seconds. The time in which the caller works with an item does
    /// not count, so there is no limit for the whole stream. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> turns it off.
    /// </summary>
    public TimeSpan StreamTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How often a failed query is repeated. The default is 2. Commands are never repeated unless they ask for it.</summary>
    public int QueryRetries { get; set; } = 2;

    /// <summary>The pause before the first retry. It doubles with each one, and a random part is added.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Is this exception worth another attempt? The default says yes to a <see cref="TimeoutException"/>, a connection that failed, and
    /// a <see cref="DbException"/> that the database driver calls transient. A failure of the kind <see cref="FailureKind.Unavailable"/> is always repeated.
    /// </summary>
    public Func<Exception, bool> ShouldRetry { get; set; } = IsTransient;

    /// <summary>The pipelines of this service provider, one for each request type.</summary>
    internal ConcurrentDictionary<Type, ResiliencePipeline> Pipelines { get; } = new();

    // EF Core puts the exception of the database into others.
    internal static bool IsTransient(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is TimeoutException or DbException { IsTransient: true } or HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError })
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The log category of <see cref="ResilienceBehavior{TRequest,TResponse}"/>.</summary>
public sealed class ResilienceLog
{
    private ResilienceLog()
    {
    }
}

/// <summary>
/// Limits the time of a request and repeats failed queries. Commands are repeated only when their <see cref="ResilienceAttribute"/>
/// says so. A request that takes too long fails with <see cref="FailureKind.Unavailable"/> and the code <c>timeout</c>.
/// </summary>
/// <remarks>All attempts share one scope, so a <c>DbContext</c> keeps what an earlier attempt has loaded.</remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="options">The settings.</param>
/// <param name="services">Finds the pipelines that attributes name.</param>
/// <param name="logger">The logger.</param>
[Honors(typeof(ResilienceAttribute))]
public sealed partial class ResilienceBehavior<TRequest, TResponse>(IOptions<RequestResilienceOptions> options, IServiceProvider services, ILogger<ResilienceLog> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private static readonly ResilienceAttribute? Attribute = typeof(TRequest).GetCustomAttribute<ResilienceAttribute>();

    /// <inheritdoc />
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var call = new Call(request, next);
        try
        {
            if (Attribute?.Pipeline is { } name)
            {
                // The telemetry of such a pipeline may write the result to the log, so it does not get to see one.
                await services.GetRequiredService<ResiliencePipelineProvider<string>>().GetPipeline(name)
                    .ExecuteAsync(static async (c, ct) => c.Response = await c.Run(ct).ConfigureAwait(false), call, cancellationToken).ConfigureAwait(false);
                return call.Response!;
            }

            var settings = options.Value;
            var pipeline = settings.Pipelines.GetOrAdd(typeof(TRequest), static (_, state) => Build(state.settings, state.logger), (settings, logger));
            return await pipeline.ExecuteAsync(static (c, ct) => c.Run(ct), call, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutRejectedException)
        {
            return next.Fail(new Failure(FailureKind.Unavailable, "timeout", "The request took too long."));
        }
    }

    private static ResiliencePipeline Build(RequestResilienceOptions settings, ILogger logger)
    {
        var builder = new ResiliencePipelineBuilder();
        var timeout = Attribute is { TimeoutSeconds: > 0 } limited ? TimeSpan.FromSeconds(limited.TimeoutSeconds) : settings.Timeout;
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            builder.AddTimeout(timeout);
        }

        var isQuery = typeof(IQuery<TResponse>).IsAssignableFrom(typeof(TRequest));
        var retries = Attribute is { Retries: >= 0 } chosen ? chosen.Retries : isQuery ? settings.QueryRetries : 0;
        if (retries > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = retries,
                Delay = settings.Delay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = arguments => new(arguments.Outcome.Exception is { } e
                    ? e is RequestFailedException { Failure.Kind: FailureKind.Unavailable } || settings.ShouldRetry(e)
                    : Outcome.FailureOf(arguments.Outcome.Result) is { Kind: FailureKind.Unavailable }),
                OnRetry = arguments =>
                {
                    LogRetry(logger, RequestName<TRequest>.Short, arguments.AttemptNumber + 1, arguments.Outcome.Exception?.GetType().FullName ?? Outcome.FailureOf(arguments.Outcome.Result)?.Code);
                    return default;
                },
            });
        }

        return builder.Build();
    }

    [LoggerMessage(1, LogLevel.Warning, "{Request} failed with {Reason}. Retry {Attempt} follows.")]
    private static partial void LogRetry(ILogger logger, string request, int attempt, string? reason);

    private sealed class Call(TRequest request, RequestPipeline<TRequest, TResponse> next)
    {
        public TResponse? Response { get; set; }

        public ValueTask<TResponse> Run(CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
    }
}
