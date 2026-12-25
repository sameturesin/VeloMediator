using Proto.Shared;
using VeloMediator;

namespace Proto.Orders;

[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
public sealed partial class OrdersModule;

public sealed record GetOrder(int Id) : IQuery<Result<string>>;
public sealed record CountOrders : IQuery<int>;
public sealed record CancelOrder(int Id) : ICommand, IAuditable;
public sealed record RunInternal : IRequest<Result<string>>;
public sealed record Broken : IQuery<int>;
internal sealed record Recalculate(int Id) : ICommand, IAuditable;

internal sealed class GetOrderHandler(Trace trace) : IRequestHandler<GetOrder, Result<string>>
{
    public async ValueTask<Result<string>> Handle(GetOrder q, CancellationToken ct) { await Task.Yield(); trace.Steps.Add("handler"); return new($"order {q.Id}", null); }
}
[HandlerLifetime(Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton)]
internal sealed class CountOrdersHandler : IRequestHandler<CountOrders, int> { public ValueTask<int> Handle(CountOrders q, CancellationToken ct) => new(42); }
internal sealed class CancelOrderHandler(Trace trace) : IRequestHandler<CancelOrder, Result> { public ValueTask<Result> Handle(CancelOrder c, CancellationToken ct) { if (c.Id < 0) throw new InvalidOperationException("negative"); trace.Steps.Add("handler"); return default; } }
internal sealed class RecalculateHandler(Trace trace) : IRequestHandler<Recalculate, Result> { public ValueTask<Result> Handle(Recalculate c, CancellationToken ct) { trace.Steps.Add("handler"); return default; } }
internal sealed class RunInternalHandler(ISender sender) : IRequestHandler<RunInternal, Result<string>>
{
    public async ValueTask<Result<string>> Handle(RunInternal r, CancellationToken ct) { var x = await sender.Send(new Recalculate(1), ct); return new("internal ok", x.Error); }
}
public sealed class BrokenDependency { public static int Attempts; public BrokenDependency() { if (Interlocked.Increment(ref Attempts) == 1) throw new InvalidOperationException("constructor failed"); } }
internal sealed class BrokenHandler(BrokenDependency d) : IRequestHandler<Broken, int> { public ValueTask<int> Handle(Broken q, CancellationToken ct) => new(d.GetHashCode() & 1 | 1); }
