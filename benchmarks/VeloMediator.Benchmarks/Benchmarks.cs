using BenchmarkDotNet.Attributes;
using Contenders.VeloSingleton10;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Benchmarks;

/// <summary>Everything is a singleton and completes synchronously: only the cost of the mediator itself.</summary>
public class SingletonSend
{
    private readonly PingHandler _handler = new();
    private readonly Ping _velo = new();
    private readonly Contenders.MediatorSingleton10.Ping _mediator = new();
    private readonly Contenders.MediatR10.Ping _mediatr = new();
    private ISender _veloSender = null!;
    private Mediator.ISender _mediatorSender = null!;
    private MediatR.ISender _mediatrSender = null!;

    [Params(0, 3, 6)]
    public int Behaviors { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _veloSender = Contenders.VeloSingleton10.Setup.Build(Behaviors, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        _mediatorSender = Contenders.MediatorSingleton10.Setup.Build(Behaviors, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
        _mediatrSender = Contenders.MediatR10.Setup.Build(Behaviors, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
    }

    [Benchmark(Baseline = true)]
    public ValueTask<Pong> Direct() => _handler.Handle(_velo, default);

    [Benchmark]
    public ValueTask<Pong> VeloMediator() => _veloSender.Send(_velo);

    [Benchmark]
    public ValueTask<Contenders.MediatorSingleton10.Pong> Mediator_3_0_2() => _mediatorSender.Send(_mediator);

    [Benchmark]
    public Task<Contenders.MediatR10.Pong> MediatR_12_5_0() => _mediatrSender.Send(_mediatr);
}

/// <summary>One operation is what a web request does: create a scope, resolve the sender, send once, dispose the scope.</summary>
public class ScopedSend
{
    private readonly Contenders.VeloScoped10.Ping _velo = new();
    private readonly Contenders.MediatorScoped10.Ping _mediator = new();
    private readonly Contenders.MediatR10.Ping _mediatr = new();
    private ServiceProvider _veloDefault = null!, _veloScoped = null!, _mediatorTransient = null!, _mediatorScoped = null!, _mediatrScoped = null!;

    [Params(0, 3, 6)]
    public int Behaviors { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _veloDefault = Contenders.VeloScoped10.Setup.Build(Behaviors, ServiceLifetime.Transient);
        _veloScoped = Contenders.VeloScoped10.Setup.Build(Behaviors, ServiceLifetime.Scoped);
        _mediatorTransient = Contenders.MediatorScoped10.Setup.Build(Behaviors, ServiceLifetime.Transient);
        _mediatorScoped = Contenders.MediatorScoped10.Setup.Build(Behaviors, ServiceLifetime.Scoped);
        _mediatrScoped = Contenders.MediatR10.Setup.Build(Behaviors, ServiceLifetime.Scoped, ServiceLifetime.Transient);
    }

    [Benchmark(Baseline = true)]
    public async Task<object> Direct()
    {
        using var scope = _veloDefault.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Contenders.VeloScoped10.PingHandler>().Handle(_velo, default);
    }

    [Benchmark]
    public async Task<object> VeloMediator()
    {
        using var scope = _veloDefault.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(_velo);
    }

    [Benchmark]
    public async Task<object> VeloMediator_ScopedBehaviors()
    {
        using var scope = _veloScoped.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(_velo);
    }

    [Benchmark]
    public async Task<object> Mediator_3_0_2_TransientBehaviors()
    {
        using var scope = _mediatorTransient.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(_mediator);
    }

    [Benchmark]
    public async Task<object> Mediator_3_0_2_ScopedBehaviors()
    {
        using var scope = _mediatorScoped.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(_mediator);
    }

    [Benchmark]
    public async Task<object> MediatR_12_5_0()
    {
        using var scope = _mediatrScoped.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(_mediatr);
    }
}

/// <summary>The handler really suspends. Singleton, three behaviors.</summary>
public class AsyncSend
{
    private readonly PingAsyncHandler _handler = new();
    private readonly PingAsync _velo = new();
    private readonly Contenders.MediatorSingleton10.PingAsync _mediator = new();
    private readonly Contenders.MediatR10.PingAsync _mediatr = new();
    private ISender _veloSender = null!;
    private Mediator.ISender _mediatorSender = null!;
    private MediatR.ISender _mediatrSender = null!;

    [GlobalSetup]
    public void Setup()
    {
        _veloSender = Contenders.VeloSingleton10.Setup.Build(3, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        _mediatorSender = Contenders.MediatorSingleton10.Setup.Build(3, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
        _mediatrSender = Contenders.MediatR10.Setup.Build(3, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
    }

    [Benchmark(Baseline = true)]
    public async Task<object> Direct() => await _handler.Handle(_velo, default);

    [Benchmark]
    public async Task<object> VeloMediator() => await _veloSender.Send(_velo);

    [Benchmark]
    public async Task<object> Mediator_3_0_2() => await _mediatorSender.Send(_mediator);

    [Benchmark]
    public async Task<object> MediatR_12_5_0() => await _mediatrSender.Send(_mediatr);
}

/// <summary>An application with 500 messages. Singleton, no behaviors: shows the cost of finding the handler.</summary>
public class LargeApplicationSend
{
    private readonly Contenders.VeloSingleton500.Ping _velo = new();
    private readonly Contenders.MediatorSingleton500.Ping _mediator = new();
    private readonly Contenders.MediatR500.Ping _mediatr = new();
    private ISender _veloSender = null!;
    private Mediator.ISender _mediatorSender = null!;
    private MediatR.ISender _mediatrSender = null!;

    [GlobalSetup]
    public void Setup()
    {
        _veloSender = Contenders.VeloSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        _mediatorSender = Contenders.MediatorSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
        _mediatrSender = Contenders.MediatR500.Setup.Build(0, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
    }

    [Benchmark(Baseline = true)]
    public ValueTask<Contenders.VeloSingleton500.Pong> VeloMediator() => _veloSender.Send(_velo);

    [Benchmark]
    public ValueTask<Contenders.MediatorSingleton500.Pong> Mediator_3_0_2() => _mediatorSender.Send(_mediator);

    [Benchmark]
    public Task<Contenders.MediatR500.Pong> MediatR_12_5_0() => _mediatrSender.Send(_mediatr);
}
