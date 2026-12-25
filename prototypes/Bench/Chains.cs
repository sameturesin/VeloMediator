using Microsoft.Extensions.DependencyInjection;
using VeloMediator;

namespace Bench.Chains;

// Candidate chain shapes that were not chosen. All of them get the handler and the behaviors from the container.
public sealed record Ping : IRequest<Pong>;
public sealed class PingHandler { public ValueTask<Pong> Handle(Ping r, CancellationToken ct) => new(Pong.Value); }

public delegate ValueTask<R> Next<in Q, R>(Q request, CancellationToken ct);
public interface IDelegateBehavior<Q, R> { ValueTask<R> Handle(Q q, Next<Q, R> next, CancellationToken ct); }
public interface INode<in Q, R> { ValueTask<R> Handle(Q q, CancellationToken ct); }
public interface INodeBehavior<Q, R> { ValueTask<R> Handle(Q q, INode<Q, R> next, CancellationToken ct); }
public interface IStructBehavior<Q, R> { ValueTask<R> Handle<TNext>(Q q, TNext next, CancellationToken ct) where TNext : struct, INode<Q, R>; }

public abstract class Pass : IDelegateBehavior<Ping, Pong>, INodeBehavior<Ping, Pong>
{
    public ValueTask<Pong> Handle(Ping q, Next<Ping, Pong> next, CancellationToken ct) => next(q, ct);
    public ValueTask<Pong> Handle(Ping q, INode<Ping, Pong> next, CancellationToken ct) => next.Handle(q, ct);
}
public sealed class B1 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }
public sealed class B2 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }
public sealed class B3 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }
public sealed class B4 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }
public sealed class B5 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }
public sealed class B6 : Pass, IStructBehavior<Ping, Pong> { public ValueTask<Pong> Handle<N>(Ping q, N n, CancellationToken ct) where N : struct, INode<Ping, Pong> => n.Handle(q, ct); }

public sealed class HandlerNode(PingHandler h) : INode<Ping, Pong> { public ValueTask<Pong> Handle(Ping q, CancellationToken ct) => h.Handle(q, ct); }
public sealed class BehaviorNode(INodeBehavior<Ping, Pong> b, INode<Ping, Pong> next) : INode<Ping, Pong> { public ValueTask<Pong> Handle(Ping q, CancellationToken ct) => b.Handle(q, next, ct); }
public readonly struct End(IServiceProvider sp) : INode<Ping, Pong> { public ValueTask<Pong> Handle(Ping q, CancellationToken ct) => sp.GetRequiredService<PingHandler>().Handle(q, ct); }
public readonly struct Link<B, N>(IServiceProvider sp, N next) : INode<Ping, Pong> where B : class, IStructBehavior<Ping, Pong> where N : struct, INode<Ping, Pong>
{ public ValueTask<Pong> Handle(Ping q, CancellationToken ct) => sp.GetRequiredService<B>().Handle(q, next, ct); }

public static class Setup
{
    public static readonly Type[] All = [typeof(B1), typeof(B2), typeof(B3), typeof(B4), typeof(B5), typeof(B6)];
    public static ServiceProvider Build(ServiceLifetime l)
    {
        IServiceCollection s = new ServiceCollection();
        s.Add(new(typeof(PingHandler), typeof(PingHandler), l));
        foreach (var b in All) s.Add(new(b, b, l));
        return s.BuildServiceProvider();
    }
    public static Next<Ping, Pong> Delegates(IServiceProvider sp, int n)
    {
        Next<Ping, Pong> next = sp.GetRequiredService<PingHandler>().Handle;
        for (var i = n - 1; i >= 0; i--) { var b = (Pass)sp.GetRequiredService(All[i]); var inner = next; next = (q, ct) => b.Handle(q, inner, ct); }
        return next;
    }
    public static INode<Ping, Pong> Nodes(IServiceProvider sp, int n)
    {
        INode<Ping, Pong> next = new HandlerNode(sp.GetRequiredService<PingHandler>());
        for (var i = n - 1; i >= 0; i--) next = new BehaviorNode((Pass)sp.GetRequiredService(All[i]), next);
        return next;
    }
    public static ValueTask<Pong> Struct(IServiceProvider sp, int n, Ping q)
    {
        var e = new End(sp);
        if (n == 0) return e.Handle(q, default);
        if (n == 3) return L<B1, Link<B2, Link<B3, End>>>(sp, L2<B2, Link<B3, End>>(sp, L2<B3, End>(sp, e))).Handle(q, default);
        return L<B1, Link<B2, Link<B3, Link<B4, Link<B5, Link<B6, End>>>>>>(sp, L2<B2, Link<B3, Link<B4, Link<B5, Link<B6, End>>>>>(sp, L2<B3, Link<B4, Link<B5, Link<B6, End>>>>(sp,
            L2<B4, Link<B5, Link<B6, End>>>(sp, L2<B5, Link<B6, End>>(sp, L2<B6, End>(sp, e)))))).Handle(q, default);
    }
    private static Link<B, N> L<B, N>(IServiceProvider sp, N n) where B : class, IStructBehavior<Ping, Pong> where N : struct, INode<Ping, Pong> => new(sp, n);
    private static Link<B, N> L2<B, N>(IServiceProvider sp, N n) where B : class, IStructBehavior<Ping, Pong> where N : struct, INode<Ping, Pong> => new(sp, n);
}
