using System.Diagnostics;

namespace VeloMediator.Internal;

/// <summary>Holds two references and is created once for each place that injects a sender, so it must stay this small.</summary>
internal sealed class Mediator : ISender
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
}
