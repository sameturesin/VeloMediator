using System.Diagnostics;

namespace VeloMediator.Internal;

/// <summary>Holds two references and is created once for each place that injects a sender, so it must stay this small.</summary>
internal sealed class Mediator : IMediator
{
    private readonly IServiceProvider _services;
    private readonly DispatchEntry?[] _table;

    public Mediator(IServiceProvider services, DispatchTable table) => (_services, _table) = (services, table.For(services));

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ((DispatchEntry<TResponse>)DispatchTable.Find(_table, request)).First.InvokeRequest(_services, request, cancellationToken);
    }

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<object?> Send(object request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return DispatchTable.Find(_table, request).InvokeObject(_services, request, cancellationToken);
    }

    [DebuggerStepThrough, StackTraceHidden]
    public IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ((StreamEntry<T>)DispatchTable.Find(_table, query)).First.InvokeStream(_services, query, cancellationToken);
    }

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        ArgumentNullException.ThrowIfNull(notification);

        // The variable may have a base type, but the handlers of the exact type are called.
        var entry = DispatchTable.TryFind(_table, notification.GetType());
        return entry is null ? default
            : typeof(TNotification).IsValueType ? ((NotificationEntry<TNotification>)entry).Publish(_services, notification, cancellationToken)
            : entry.PublishObject(_services, notification, cancellationToken);
    }

    public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return DispatchTable.TryFind(_table, notification.GetType()) is { } entry ? entry.PublishObject(_services, notification, cancellationToken)
            : notification is INotification ? default
            : throw new ArgumentException($"'{notification.GetType()}' is not a notification.", nameof(notification));
    }
}
