using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace VeloMediator.Internal;

/// <summary>One notification that waits for its handlers.</summary>
internal abstract class BackgroundWork
{
    public abstract Task Run(IServiceProvider root, Action<Exception, Type, Type> onError, CancellationToken cancellationToken);
}

/// <summary>
/// Runs background notifications one after the other. One instance for each root provider, and only when a notification uses the strategy.
/// Reading starts with the first notification. The host empties the queue when it stops; an application without a host calls StopAsync itself.
/// </summary>
internal sealed partial class BackgroundQueue(IServiceProvider root, BackgroundOptions options, ILoggerFactory? loggers = null) : IHostedService, IDisposable
{
    private readonly Channel<BackgroundWork> _channel = Channel.CreateBounded<BackgroundWork>(new BoundedChannelOptions(options.Capacity));
    private readonly CancellationTokenSource _abort = new();
    private readonly AsyncLocal<bool> _isWorker = new();
    private readonly ILogger _logger = loggers?.CreateLogger("VeloMediator.Background") ?? NullLogger.Instance;
    private readonly Lock _lock = new();
    private Task? _reader;

    /// <summary>Waits when the queue is full, so that a fast publisher cannot use up the memory.</summary>
    public ValueTask Enqueue(BackgroundWork work, CancellationToken cancellationToken)
    {
        if (_reader is null)
        {
            Start();
        }

        if (_channel.Writer.TryWrite(work))
        {
            return default;
        }

        // A background handler that waits for space would wait for itself. After the shutdown nobody reads any more. In both cases the
        // publisher does the work, so nothing is lost.
        return _isWorker.Value ? new(Run(work)) : Wait(work, cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Finishes what is waiting, at most until the time limit or until the host gives up.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.Writer.TryComplete();
        Task? reader;
        lock (_lock)
        {
            reader = _reader;
        }

        if (reader is null || reader.IsCompleted)
        {
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(options.ShutdownTimeout);
        await reader.WaitAsync(limit.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!reader.IsCompleted)
        {
            Abort();
        }
    }

    // The provider refuses new scopes from now on, so what still waits cannot be handled any more.
    public void Dispose()
    {
        _channel.Writer.TryComplete();
        Abort();
        _abort.Dispose();
    }

    private void Abort()
    {
        if (!_abort.IsCancellationRequested)
        {
            _abort.Cancel();
            ReportLost(0);
        }
    }

    /// <summary>
    /// Takes out what still waits, instead of only counting it: the reader may be taking something at the same moment, and then only
    /// one of the two may report it.
    /// </summary>
    private void ReportLost(int count)
    {
        while (_channel.Reader.TryRead(out _))
        {
            count++;
        }

        if (count > 0)
        {
            LogLost(count);
        }
    }

    private void Start()
    {
        lock (_lock)
        {
            if (_reader is null)
            {
                // The reader must not inherit the request that happens to be the first publisher: its user, culture or trace.
                using (ExecutionContext.SuppressFlow())
                {
                    _reader = Task.Run(Read);
                }
            }
        }
    }

    private async Task Read()
    {
        _isWorker.Value = true;
        await foreach (var work in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (_abort.IsCancellationRequested)
            {
                ReportLost(1); // this one is not in the queue any more
                return;
            }

            await Run(work).ConfigureAwait(false);
        }
    }

    private Task Run(BackgroundWork work) => work.Run(root, LogError, _abort.Token);

    private async ValueTask Wait(BackgroundWork work, CancellationToken cancellationToken)
    {
        try
        {
            await _channel.Writer.WriteAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            await Run(work).ConfigureAwait(false);
        }
    }

    private void LogError(Exception exception, Type notification, Type handler)
    {
        if (exception is OperationCanceledException && _abort.IsCancellationRequested)
        {
            LogStopped(handler, notification);
        }
        else
        {
            LogFailed(exception, handler, notification);
        }
    }

    [LoggerMessage(1, LogLevel.Error, "{Handler} failed for the background notification {Notification}")]
    private partial void LogFailed(Exception exception, Type handler, Type notification);

    [LoggerMessage(2, LogLevel.Warning, "{Handler} was stopped by the shutdown while it handled {Notification}")]
    private partial void LogStopped(Type handler, Type notification);

    [LoggerMessage(3, LogLevel.Warning, "The application stopped before {Count} background notifications were handled")]
    private partial void LogLost(int count);
}
