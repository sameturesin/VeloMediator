using System.Diagnostics;

namespace VeloMediator.Internal;

/// <summary>Holds two references and is created once for each place that injects a sender, so it must stay this small.</summary>
internal sealed class Mediator : IMediator
{
    internal readonly IServiceProvider Services;
    internal readonly DispatchEntry?[] Table;

    public Mediator(IServiceProvider services, DispatchTable table) => (Services, Table) = (services, table.For(services));

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var entry = (DispatchEntry<TResponse>)DispatchTable.Find(Table, request);
        return Telemetry.IsOn ? Traced(entry, request, cancellationToken) : entry.First.InvokeRequest(Services, request, cancellationToken);
    }

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<object?> Send(object request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var entry = DispatchTable.Find(Table, request);
        return Telemetry.IsOn ? TracedObject(entry, request, cancellationToken) : entry.InvokeObject(Services, request, cancellationToken);
    }

    [DebuggerStepThrough, StackTraceHidden]
    public IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var entry = (StreamEntry<T>)DispatchTable.Find(Table, query);
        var items = entry.First.InvokeStream(Services, query, cancellationToken);
        return Telemetry.IsOn ? Telemetry.Trace(entry, items, cancellationToken) : items;
    }

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        ArgumentNullException.ThrowIfNull(notification);

        // The variable may have a base type, but the handlers of the exact type are called.
        var entry = DispatchTable.TryFind(Table, notification.GetType());
        return entry is null ? default
            : Telemetry.IsOn ? Traced(entry, notification, cancellationToken)
            : typeof(TNotification).IsValueType ? ((NotificationEntry<TNotification>)entry).Publish(Services, notification, cancellationToken)
            : entry.PublishObject(Services, notification, cancellationToken);
    }

    public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return DispatchTable.TryFind(Table, notification.GetType()) is { } entry
            ? Telemetry.IsOn ? Traced(entry, notification, cancellationToken) : entry.PublishObject(Services, notification, cancellationToken)
            : notification is INotification ? default
            : throw new ArgumentException($"'{notification.GetType()}' is not a notification.", nameof(notification));
    }

    // Not inline above: the closure would be allocated on entry, also when nobody listens.
    private ValueTask<TResponse> Traced<TResponse>(DispatchEntry<TResponse> entry, IRequest<TResponse> request, CancellationToken cancellationToken)
        => Telemetry.Trace(entry, () => entry.First.InvokeRequest(Services, request, cancellationToken), cancellationToken);

    private ValueTask<object?> TracedObject(DispatchEntry entry, object request, CancellationToken cancellationToken)
        => Telemetry.Trace(entry, () => entry.InvokeObject(Services, request, cancellationToken), cancellationToken);

    private ValueTask Traced(DispatchEntry entry, object notification, CancellationToken cancellationToken)
        => Telemetry.Trace("Publish", entry, () => entry.PublishObject(Services, notification, cancellationToken), cancellationToken);
}
