using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;

namespace VeloMediator.Behaviors;

/// <summary>Settings of <see cref="CircuitBreakerBehavior{TRequest,TResponse}"/>.</summary>
public sealed class RequestCircuitBreakerOptions
{
    private readonly Dictionary<string, Action<RequestCircuitBreakerOptions>> _circuits = new(StringComparer.Ordinal);

    /// <summary>The share of failed requests that opens a circuit. The default is 0.5, which is every second one.</summary>
    public double FailureRatio { get; set; } = 0.5;

    /// <summary>
    /// With fewer requests than this within <see cref="SamplingDuration"/>, a circuit stays closed whatever happens. The default is 10, the
    /// least is 2.
    /// </summary>
    public int MinimumThroughput { get; set; } = 10;

    /// <summary>The time over which requests are counted. The default is 30 seconds, the least is half a second.</summary>
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long an open circuit refuses requests before it lets one through as a test. The default is 30 seconds, the least is half a second.
    /// </summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Does this exception mean that the service is broken? The default says yes to a <see cref="TimeoutException"/>, a connection that
    /// failed, an HTTP status of 500 and above, a <see cref="DbException"/> that the database driver calls transient, and a call that a Polly
    /// pipeline has refused or stopped. A failure of the kind <see cref="FailureKind.Unavailable"/> always counts.
    /// </summary>
    public Func<Exception, bool> ShouldCount { get; set; } = static e => e is ExecutionRejectedException || RequestResilienceOptions.IsTransient(e);

    /// <summary>The circuits of this service provider.</summary>
    internal ConcurrentDictionary<string, ResiliencePipeline> Pipelines { get; } = new(StringComparer.Ordinal);

    /// <summary>The circuits that the current request is already in.</summary>
    internal AsyncLocal<Entered?> Current { get; } = new();

    /// <summary>Changes the settings of one circuit. What is not set comes from these options.</summary>
    /// <param name="circuit">The name in <see cref="CircuitBreakerAttribute"/>.</param>
    /// <param name="configure">Changes a copy of these options.</param>
    public void For(string circuit, Action<RequestCircuitBreakerOptions> configure)
    {
        ArgumentException.ThrowIfNullOrEmpty(circuit);
        ArgumentNullException.ThrowIfNull(configure);
        _circuits[circuit] = _circuits.TryGetValue(circuit, out var earlier) ? earlier + configure : configure;
    }

    /// <summary>The settings of one circuit. The copy is made late, so the order of the calls that configure does not matter.</summary>
    internal RequestCircuitBreakerOptions Of(string circuit)
    {
        if (!_circuits.TryGetValue(circuit, out var configure))
        {
            return this;
        }

        var copy = new RequestCircuitBreakerOptions
        {
            FailureRatio = FailureRatio,
            MinimumThroughput = MinimumThroughput,
            SamplingDuration = SamplingDuration,
            BreakDuration = BreakDuration,
            ShouldCount = ShouldCount,
        };
        configure(copy);
        return copy;
    }

    internal sealed record Entered(string Circuit, Entered? Outer)
    {
        public bool Contains(string circuit) => Circuit == circuit || Outer?.Contains(circuit) == true;
    }
}

/// <summary>The log category of <see cref="CircuitBreakerBehavior{TRequest,TResponse}"/>.</summary>
public sealed class CircuitBreakerLog
{
    private CircuitBreakerLog()
    {
    }
}

/// <summary>
/// Stops sending requests to a service that keeps failing. When too many requests with the same <see cref="CircuitBreakerAttribute"/> fail,
/// the next ones fail at once with <see cref="FailureKind.Unavailable"/> and the code <c>circuit.open</c>. After a pause, one request tests
/// whether the service works again.
/// </summary>
/// <remarks>
/// Add it before <see cref="ResilienceBehavior{TRequest,TResponse}"/>, so that a request that took too long counts, and after
/// <see cref="CachingBehavior{TRequest,TResponse}"/>, which can still answer while the service is broken. Each server counts for itself.
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="options">The settings.</param>
/// <param name="logger">The logger.</param>
[Honors(typeof(CircuitBreakerAttribute))]
public sealed partial class CircuitBreakerBehavior<TRequest, TResponse>(IOptions<RequestCircuitBreakerOptions> options, ILogger<CircuitBreakerLog> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private static readonly string? Circuit = typeof(TRequest).GetCustomAttribute<CircuitBreakerAttribute>()?.Circuit;

    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => Circuit is null ? next.Invoke(request, cancellationToken) : Protect(Circuit, request, next, cancellationToken);

    private async ValueTask<TResponse> Protect(string circuit, TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.Current.Value?.Contains(circuit) == true)
        {
            // Sent by a handler that is in the same circuit. As a test request, that one would otherwise be refused by itself, for ever.
            return await next.Invoke(request, cancellationToken).ConfigureAwait(false);
        }

        var pipeline = settings.Pipelines.GetOrAdd(circuit, static (name, state) => Build(name, state.settings.Of(name), state.logger), (settings, logger));
        var call = new Call(circuit, settings, request, next);
        try
        {
            return await pipeline.ExecuteAsync(static (c, ct) => c.Run(ct), call, cancellationToken).ConfigureAwait(false);
        }
        catch (BrokenCircuitException) when (!call.HasStarted) // the handler may have circuits of its own
        {
            return next.Fail(new Failure(FailureKind.Unavailable, "circuit.open", "A service that is needed for this does not work at the moment. Try again later."));
        }
    }

    private static ResiliencePipeline Build(string circuit, RequestCircuitBreakerOptions settings, ILogger logger)
    {
        var state = new CircuitBreakerStateProvider();
        return new ResiliencePipelineBuilder().AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = settings.FailureRatio,
            MinimumThroughput = settings.MinimumThroughput,
            SamplingDuration = settings.SamplingDuration,
            BreakDuration = settings.BreakDuration,
            StateProvider = state,
            ShouldHandle = arguments => new(arguments.Outcome.Exception switch
            {
                null => Outcome.FailureOf(arguments.Outcome.Result) is { Kind: FailureKind.Unavailable },
                RequestFailedException { Failure.Kind: FailureKind.Unavailable } => true,
                // A canceled request says nothing about the service. As a test request it must not close the circuit.
                OperationCanceledException when state.CircuitState == CircuitState.HalfOpen => true,
                var e => settings.ShouldCount(e),
            }),
            OnOpened = arguments =>
            {
                LogOpened(logger, circuit, arguments.BreakDuration.TotalSeconds, arguments.Outcome.Exception?.GetType().FullName ?? Outcome.FailureOf(arguments.Outcome.Result)?.Code);
                return default;
            },
            OnClosed = _ =>
            {
                LogClosed(logger, circuit);
                return default;
            },
        }).Build();
    }

    [LoggerMessage(1, LogLevel.Error, "The circuit {Circuit} is open for {Seconds} seconds. The last request failed with {Reason}.")]
    private static partial void LogOpened(ILogger logger, string circuit, double seconds, string? reason);

    [LoggerMessage(2, LogLevel.Information, "The circuit {Circuit} is closed again.")]
    private static partial void LogClosed(ILogger logger, string circuit);

    private sealed class Call(string circuit, RequestCircuitBreakerOptions settings, TRequest request, RequestPipeline<TRequest, TResponse> next)
    {
        public bool HasStarted { get; private set; }

        // Async, so that the change of Current ends with the method.
        public async ValueTask<TResponse> Run(CancellationToken cancellationToken)
        {
            HasStarted = true;
            settings.Current.Value = new(circuit, settings.Current.Value);
            return await next.Invoke(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
