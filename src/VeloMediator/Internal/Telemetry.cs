using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;

namespace VeloMediator.Internal;

/// <summary>
/// Traces and metrics under the name "VeloMediator". Only type names and outcomes are recorded, never the content of a message or the
/// text of an exception. These objects belong to the process, as .NET intends; nothing of a service provider is kept here.
/// </summary>
internal static class Telemetry
{
    public const string Name = "VeloMediator";

    private static readonly string? s_version = typeof(Telemetry).Assembly.GetName().Version?.ToString(3);
    private static readonly ActivitySource s_source = new(Name, s_version);
    private static readonly Meter s_meter = new(Name, s_version);

    // The bounds that OpenTelemetry recommends for durations, extended downwards: many messages never leave the process.
    private static readonly Histogram<double> s_duration = s_meter.CreateHistogram(
        "velomediator.message.duration",
        "s",
        "Time from the call of the mediator until the message was handled.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = new double[] { 0.0001, 0.0005, 0.001, 0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10 } });

    /// <summary>Does anybody listen? Two field reads, so that a send without a listener costs practically nothing.</summary>
    public static bool IsOn
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => s_source.HasListeners() || s_duration.Enabled;
    }

    /// <summary>
    /// Creates the source and the meter while the application still registers its services. Otherwise the first message would wait until
    /// .NET has loaded its diagnostics library, which takes some milliseconds. A message that is faster than this waits as usual.
    /// </summary>
    public static void Prepare() => ThreadPool.UnsafeQueueUserWorkItem(static _ => RuntimeHelpers.RunClassConstructor(typeof(Telemetry).TypeHandle), null);

    /// <summary>The place in a trace from which background work was started.</summary>
    public static ActivityContext CurrentContext => s_source.HasListeners() ? Activity.Current?.Context ?? default : default;

    public static async ValueTask<T> Trace<T>(DispatchEntry entry, Func<ValueTask<T>> send, CancellationToken cancellationToken)
    {
        using var measurement = new Measurement("Send", entry);
        try
        {
            var response = await send().ConfigureAwait(false);
            if (response is IHasFailure { Failure: { } failure })
            {
                measurement.Fail(failure.Kind);
            }

            return response;
        }
        catch (Exception e)
        {
            measurement.Fail(e, cancellationToken);
            throw;
        }
    }

    public static async ValueTask Trace(string operation, DispatchEntry entry, Func<ValueTask> publish, CancellationToken cancellationToken, ActivityContext parent = default)
    {
        using var measurement = new Measurement(operation, entry, parent);
        try
        {
            await publish().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            measurement.Fail(e, cancellationToken);
            throw;
        }
    }

    /// <summary>Measures from the first item asked for until the reader stops, so the work of the reader is included.</summary>
    public static async IAsyncEnumerable<T> Trace<T>(DispatchEntry entry, IAsyncEnumerable<T> items, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var measurement = new Measurement("Stream", entry);
        await using var reader = items.ConfigureAwait(false).WithCancellation(cancellationToken).GetAsyncEnumerator();
        while (true)
        {
            try
            {
                // The reader of the items has a context of its own, so the activity is not current any more after each item.
                measurement.MakeCurrent();
                if (!await reader.MoveNextAsync())
                {
                    break;
                }
            }
            catch (Exception e)
            {
                measurement.Fail(e, cancellationToken);
                throw;
            }

            yield return reader.Current;
        }
    }

    /// <summary>One activity and one value of the histogram.</summary>
    private sealed class Measurement : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();
        private readonly DispatchEntry _entry;
        private readonly Activity? _activity;
        private string? _error;
        private FailureKind? _failure;

        public Measurement(string operation, DispatchEntry entry, ActivityContext parent = default)
        {
            _entry = entry;
            if (s_source.HasListeners())
            {
                _activity = s_source.StartActivity($"{operation} {entry.Message.Name}", ActivityKind.Internal, parent);
                _activity?.SetTag("velomediator.message.type", entry.Message.FullName).SetTag("velomediator.message.kind", entry.Kind);
            }
        }

        public void MakeCurrent()
        {
            if (_activity is not null)
            {
                Activity.Current = _activity;
            }
        }

        /// <summary>
        /// The request was refused or failed without an exception. Only the kind is recorded: the texts may repeat what a user typed. A
        /// request that is not valid is no error of the application, so only the kinds that an operator should look at mark the activity.
        /// </summary>
        public void Fail(FailureKind kind)
        {
            _failure = kind;
            _activity?.SetTag("velomediator.failure.kind", NameOf(kind));
            if (kind is FailureKind.Unexpected or FailureKind.Unavailable)
            {
                _activity?.SetStatus(ActivityStatusCode.Error);
            }
        }

        public void Fail(Exception exception, CancellationToken cancellationToken)
        {
            // The caller changed its mind. That is not an error, but the short duration should be explainable.
            if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                _error = "canceled";
                _activity?.SetTag("velomediator.canceled", true);
                return;
            }

            if (exception is RequestFailedException { Failure.Kind: var kind })
            {
                // The same refusal, only that the response type cannot hold it.
                Fail(kind);
                _error = exception.GetType().FullName;
                _activity?.SetTag("error.type", _error);
                return;
            }

            _error = exception.GetType().FullName;
            _activity?.SetTag("error.type", _error).SetStatus(ActivityStatusCode.Error);
        }

        public void Dispose()
        {
            _activity?.Dispose();
            if (s_duration.Enabled)
            {
                var tags = new TagList { { "velomediator.message.type", _entry.Message.FullName }, { "velomediator.message.kind", _entry.Kind } };
                if (_error is not null)
                {
                    tags.Add("error.type", _error);
                }

                if (_failure is { } failure)
                {
                    tags.Add("velomediator.failure.kind", NameOf(failure));
                }

                s_duration.Record(Stopwatch.GetElapsedTime(_start).TotalSeconds, tags);
            }
        }

        private static string NameOf(FailureKind kind) => kind switch
        {
            FailureKind.Validation => "validation",
            FailureKind.Unauthorized => "unauthorized",
            FailureKind.Forbidden => "forbidden",
            FailureKind.NotFound => "not_found",
            FailureKind.Conflict => "conflict",
            FailureKind.Unavailable => "unavailable",
            _ => "unexpected",
        };
    }
}
