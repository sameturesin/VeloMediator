using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator;

var config = ManualConfig.CreateEmpty().AddColumnProvider(DefaultColumnProviders.Instance).AddLogger(ConsoleLogger.Default).AddExporter(MarkdownExporter.GitHub)
    .AddDiagnoser(MemoryDiagnoser.Default)
    .AddJob(Job.Default.WithWarmupCount(6).WithIterationCount(10).WithIterationTime(Perfolizer.Horology.TimeInterval.FromMilliseconds(200)));
BenchmarkSwitcher.FromAssembly(typeof(SingletonSend).Assembly).Run(args, config);

public sealed class Pong { public static readonly Pong Value = new(); }
[MediatorModule] public sealed partial class SingletonModule;
public sealed record Ping : IRequest<Pong>;
public sealed record PingAsync : IRequest<Pong>;
public sealed record ScopedPing : IRequest<Pong>;
[HandlerLifetime(ServiceLifetime.Singleton)] public sealed class PingHandler : IRequestHandler<Ping, Pong> { public ValueTask<Pong> Handle(Ping r, CancellationToken ct) => new(Pong.Value); }
[HandlerLifetime(ServiceLifetime.Singleton)] public sealed class PingAsyncHandler : IRequestHandler<PingAsync, Pong> { public async ValueTask<Pong> Handle(PingAsync r, CancellationToken ct) { await Task.Yield(); return Pong.Value; } }
public sealed class ScopedPingHandler : IRequestHandler<ScopedPing, Pong> { public ValueTask<Pong> Handle(ScopedPing r, CancellationToken ct) => new(Pong.Value); }
public abstract class Pass<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken ct) => next.Invoke(q, ct); }
public sealed class B1<Q, R> : Pass<Q, R> where Q : IRequest<R>;
public sealed class B2<Q, R> : Pass<Q, R> where Q : IRequest<R>;
public sealed class B3<Q, R> : Pass<Q, R> where Q : IRequest<R>;
public sealed class B4<Q, R> : Pass<Q, R> where Q : IRequest<R>;
public sealed class B5<Q, R> : Pass<Q, R> where Q : IRequest<R>;
public sealed class B6<Q, R> : Pass<Q, R> where Q : IRequest<R>;

public sealed record RPing : MediatR.IRequest<Pong>;
public sealed record RPingAsync : MediatR.IRequest<Pong>;
public sealed class RPingHandler : MediatR.IRequestHandler<RPing, Pong> { public Task<Pong> Handle(RPing r, CancellationToken ct) => Task.FromResult(Pong.Value); }
public sealed class RPingAsyncHandler : MediatR.IRequestHandler<RPingAsync, Pong> { public async Task<Pong> Handle(RPingAsync r, CancellationToken ct) { await Task.Yield(); return Pong.Value; } }
public abstract class RPass<Q, R> : MediatR.IPipelineBehavior<Q, R> where Q : notnull { public Task<R> Handle(Q q, MediatR.RequestHandlerDelegate<R> next, CancellationToken ct) => next(ct); }
public sealed class R1<Q, R> : RPass<Q, R> where Q : notnull;
public sealed class R2<Q, R> : RPass<Q, R> where Q : notnull;
public sealed class R3<Q, R> : RPass<Q, R> where Q : notnull;
public sealed class R4<Q, R> : RPass<Q, R> where Q : notnull;
public sealed class R5<Q, R> : RPass<Q, R> where Q : notnull;
public sealed class R6<Q, R> : RPass<Q, R> where Q : notnull;

public static class Providers
{
    public static ServiceProvider Velo(int n, ServiceLifetime l) => new ServiceCollection().AddMediator(m =>
    {
        m.AddModule<SingletonModule>();
        if (n >= 1) m.AddBehavior(typeof(B1<,>), l);
        if (n >= 2) m.AddBehavior(typeof(B2<,>), l);
        if (n >= 3) m.AddBehavior(typeof(B3<,>), l);
        if (n >= 4) m.AddBehavior(typeof(B4<,>), l);
        if (n >= 5) m.AddBehavior(typeof(B5<,>), l);
        if (n >= 6) m.AddBehavior(typeof(B6<,>), l);
    }).BuildServiceProvider();
    public static ServiceProvider MediatR(int n, ServiceLifetime l)
    {
        var s = new ServiceCollection();
        s.AddMediatR(c =>
        {
            c.Lifetime = l;
            c.RegisterServicesFromAssembly(typeof(RPing).Assembly);
            foreach (var b in new[] { typeof(R1<,>), typeof(R2<,>), typeof(R3<,>), typeof(R4<,>), typeof(R5<,>), typeof(R6<,>) }.Take(n)) c.AddOpenBehavior(b, l);
        });
        return s.BuildServiceProvider();
    }
}

public class SingletonSend
{
    [Params(0, 3, 6)] public int Behaviors;
    private readonly Ping _ping = new(); private readonly RPing _rping = new(); private readonly Bench.MediatorSingleton.Ping _mping = new(); private readonly Bench.Chains.Ping _cping = new();
    private readonly PingHandler _direct = new();
    private ISender _velo = null!; private MediatR.ISender _mediatr = null!; private Mediator.ISender _mediator = null!;
    private Bench.Chains.Next<Bench.Chains.Ping, Pong> _delegates = null!; private Bench.Chains.INode<Bench.Chains.Ping, Pong> _nodes = null!; private IServiceProvider _chains = null!;
    [GlobalSetup] public void Setup()
    {
        _velo = Providers.Velo(Behaviors, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        _mediatr = Providers.MediatR(Behaviors, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
        _mediator = Bench.MediatorSingleton.Setup.Build(Behaviors).GetRequiredService<Mediator.ISender>();
        _chains = Bench.Chains.Setup.Build(ServiceLifetime.Singleton);
        _delegates = Bench.Chains.Setup.Delegates(_chains, Behaviors); _nodes = Bench.Chains.Setup.Nodes(_chains, Behaviors);
    }
    [Benchmark(Baseline = true)] public ValueTask<Pong> Direct() => _direct.Handle(_ping, default);
    [Benchmark] public ValueTask<Pong> VeloMediator() => _velo.Send(_ping);
    [Benchmark] public ValueTask<Pong> VeloMediator_Intercepted() => InterceptedSend.Send<Ping, Pong>(_velo, _ping);
    [Benchmark] public ValueTask<Bench.MediatorSingleton.Pong> Mediator_302() => _mediator.Send(_mping);
    [Benchmark] public Task<Pong> MediatR_1250() => _mediatr.Send(_rping);
    [Benchmark] public ValueTask<Pong> ChainOnly_Delegate() => _delegates(_cping, default);
    [Benchmark] public ValueTask<Pong> ChainOnly_Interface() => _nodes.Handle(_cping, default);
    [Benchmark] public ValueTask<Pong> ChainOnly_StructGeneric() => Bench.Chains.Setup.Struct(_chains, Behaviors, _cping);
}

/// <summary>One operation is one web request: create a scope, resolve the sender, send once, dispose the scope.</summary>
public class ScopedSend
{
    [Params(0, 3, 6)] public int Behaviors;
    private readonly ScopedPing _ping = new(); private readonly RPing _rping = new(); private readonly Bench.MediatorScoped.Ping _mping = new(); private readonly Bench.Chains.Ping _cping = new();
    private ServiceProvider _velo = null!, _mediatr = null!, _mediator = null!, _chains = null!;
    [GlobalSetup] public void Setup()
    {
        _velo = Providers.Velo(Behaviors, ServiceLifetime.Scoped); _mediatr = Providers.MediatR(Behaviors, ServiceLifetime.Scoped);
        _mediator = Bench.MediatorScoped.Setup.Build(Behaviors); _chains = Bench.Chains.Setup.Build(ServiceLifetime.Scoped);
    }
    [Benchmark(Baseline = true)] public async Task<Pong> Direct() { using var s = _velo.CreateScope(); return await s.ServiceProvider.GetRequiredService<ScopedPingHandler>().Handle(_ping, default); }
    [Benchmark] public async Task<Pong> VeloMediator() { using var s = _velo.CreateScope(); return await s.ServiceProvider.GetRequiredService<ISender>().Send(_ping); }
    [Benchmark] public async Task<object> Mediator_302() { using var s = _mediator.CreateScope(); return await s.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(_mping); }
    [Benchmark] public async Task<Pong> MediatR_1250() { using var s = _mediatr.CreateScope(); return await s.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(_rping); }
    [Benchmark] public async Task<Pong> ChainOnly_Delegate() { using var s = _chains.CreateScope(); return await Bench.Chains.Setup.Delegates(s.ServiceProvider, Behaviors)(_cping, default); }
    [Benchmark] public async Task<Pong> ChainOnly_Interface() { using var s = _chains.CreateScope(); return await Bench.Chains.Setup.Nodes(s.ServiceProvider, Behaviors).Handle(_cping, default); }
    [Benchmark] public async Task<Pong> ChainOnly_StructGeneric() { using var s = _chains.CreateScope(); return await Bench.Chains.Setup.Struct(s.ServiceProvider, Behaviors, _cping); }
}

/// <summary>The handler really suspends. Three pass-through behaviors, singleton.</summary>
public class AsyncSend
{
    private readonly PingAsync _ping = new(); private readonly RPingAsync _rping = new(); private readonly Bench.MediatorSingleton.PingAsync _mping = new(); private readonly PingAsyncHandler _direct = new();
    private ISender _velo = null!; private MediatR.ISender _mediatr = null!; private Mediator.ISender _mediator = null!;
    [GlobalSetup] public void Setup()
    {
        _velo = Providers.Velo(3, ServiceLifetime.Singleton).GetRequiredService<ISender>(); _mediatr = Providers.MediatR(3, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
        _mediator = Bench.MediatorSingleton.Setup.Build(3).GetRequiredService<Mediator.ISender>();
    }
    [Benchmark(Baseline = true)] public async Task<Pong> Direct() => await _direct.Handle(_ping, default);
    [Benchmark] public async Task<Pong> VeloMediator() => await _velo.Send(_ping);
    [Benchmark] public async Task<object> Mediator_302() => await _mediator.Send(_mping);
    [Benchmark] public async Task<Pong> MediatR_1250() => await _mediatr.Send(_rping);
}
