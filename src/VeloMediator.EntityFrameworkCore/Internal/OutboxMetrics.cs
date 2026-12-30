using System.Diagnostics.Metrics;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>
/// The state of one outbox as metrics. The numbers belong to a database, so nothing here is static. All servers with a worker report the
/// same ones.
/// </summary>
internal sealed class OutboxMetrics : IDisposable
{
    // The same name as in the core, so that an application names one meter only.
    private readonly Meter _meter = new("VeloMediator", typeof(OutboxMetrics).Assembly.GetName().Version?.ToString(3));
    private readonly ObservableGauge<int> _messages;
    private readonly ObservableGauge<double> _oldest;
    private readonly KeyValuePair<string, object?> _context;
    private volatile OutboxStatus? _status;

    public OutboxMetrics(string context)
    {
        _context = new("velomediator.outbox.context", context);
        _messages = _meter.CreateObservableGauge("velomediator.outbox.messages", Count, "{message}", "Messages of the outbox that are not delivered.");
        _oldest = _meter.CreateObservableGauge("velomediator.outbox.oldest_waiting", Age, "s", "For how long the oldest message that is due has been waiting for a worker.");
    }

    public bool IsOn => _messages.Enabled || _oldest.Enabled;

    /// <summary>Null when the numbers are not known. Then nothing is reported.</summary>
    public OutboxStatus? Status
    {
        set => _status = value;
    }

    public void Dispose() => _meter.Dispose();

    private Measurement<int>[] Count() => _status is not { } s ? [] :
    [
        State(s.Waiting, "waiting"),
        State(s.Running, "running"),
        State(s.Retrying, "retrying"),
        State(s.Scheduled, "scheduled"),
        State(s.GivenUp, "given_up"),
    ];

    private Measurement<double>[] Age() => _status is { } s ? [new(s.OldestWaiting.TotalSeconds, _context)] : [];

    private Measurement<int> State(int count, string state) => new(count, _context, new("velomediator.outbox.state", state));
}
