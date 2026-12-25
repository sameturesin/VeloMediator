using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Benchmarks;

/// <summary>
/// Compares the libraries in turns of about a millisecond within one process, so that interference on a shared machine hits all of
/// them alike. Prints the median and the fastest tenth of the turns. Run it in several processes: run-interleaved.sh does.
/// </summary>
internal static class Interleaved
{
    private const int Rounds = 300;

    public static void Run(string? only)
    {
        foreach (var behaviors in new[] { 0, 3, 6 })
        {
            var direct = new Contenders.VeloSingleton10.PingHandler();
            var velo = Contenders.VeloSingleton10.Setup.Build(behaviors, ServiceLifetime.Singleton).GetRequiredService<ISender>();
            var mediator = Contenders.MediatorSingleton10.Setup.Build(behaviors, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
            var mediatr = Contenders.MediatR10.Setup.Build(behaviors, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
            Compare($"singleton,{behaviors}", 20_000, only,
                ("Direct", n => Direct(direct, n)), ("VeloMediator", n => Velo(velo, n)), ("VeloMediator (interceptor)", n => VeloDirect(velo, n)), ("Mediator 3.0.2", n => Mediator(mediator, n)), ("MediatR 12.5.0", n => MediatR(mediatr, n)));
        }

        var velo500 = Contenders.VeloSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        var mediator500 = Contenders.MediatorSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
        var mediatr500 = Contenders.MediatR500.Setup.Build(0, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
        Compare("singleton 500 messages,0", 20_000, only,
            ("VeloMediator", n => Velo500(velo500, n)), ("Mediator 3.0.2", n => Mediator500(mediator500, n)), ("MediatR 12.5.0", n => MediatR500(mediatr500, n)));

        {
            var direct = new Contenders.VeloSingleton10.PingAsyncHandler();
            var velo = Contenders.VeloSingleton10.Setup.Build(3, ServiceLifetime.Singleton).GetRequiredService<ISender>();
            var mediator = Contenders.MediatorSingleton10.Setup.Build(3, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
            var mediatr = Contenders.MediatR10.Setup.Build(3, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
            Compare("async singleton,3", 1_000, only,
                ("Direct", n => DirectAsync(direct, n).Wait()), ("VeloMediator", n => VeloAsync(velo, n).Wait()),
                ("Mediator 3.0.2", n => MediatorAsync(mediator, n).Wait()), ("MediatR 12.5.0", n => MediatRAsync(mediatr, n).Wait()));
        }

        // The last column counts listeners here, not behaviors.
        {
            var velo = Contenders.VeloSingleton10.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<IPublisher>();
            var mediator = Contenders.MediatorSingleton10.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<Mediator.IPublisher>();
            var mediatr = Contenders.MediatR10.Setup.Build(0, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.IPublisher>();
            Compare("publish to listeners (singleton),1", 10_000, only,
                ("VeloMediator", n => Publish(velo, new Contenders.VeloSingleton10.Note1(), n)), ("VeloMediator (interceptor)", n => PublishDirect(velo, n)), ("Mediator 3.0.2", n => Publish(mediator, new Contenders.MediatorSingleton10.Note1(), n)),
                ("MediatR 12.5.0", n => Publish(mediatr, new Contenders.MediatR10.Note1(), n)));
            Compare("publish to listeners (singleton),5", 5_000, only,
                ("VeloMediator", n => Publish(velo, new Contenders.VeloSingleton10.Note5(), n)), ("VeloMediator (interceptor)", n => PublishDirect5(velo, n)), ("Mediator 3.0.2", n => Publish(mediator, new Contenders.MediatorSingleton10.Note5(), n)),
                ("MediatR 12.5.0", n => Publish(mediatr, new Contenders.MediatR10.Note5(), n)));
        }

        {
            var velo = Contenders.VeloScoped10.Setup.Build(0, ServiceLifetime.Transient);
            var mediator = Contenders.MediatorScoped10.Setup.Build(0, ServiceLifetime.Transient);
            var mediatr = Contenders.MediatR10.Setup.Build(0, ServiceLifetime.Scoped, ServiceLifetime.Transient);
            Compare("publish to listeners (scoped),1", 2_000, only,
                ("VeloMediator", n => ScopedPublish(velo, new Contenders.VeloScoped10.Note1(), n)), ("Mediator 3.0.2", n => ScopedPublishMediator(mediator, new Contenders.MediatorScoped10.Note1(), n)),
                ("MediatR 12.5.0", n => ScopedPublishMediatR(mediatr, new Contenders.MediatR10.Note1(), n)));
            Compare("publish to listeners (scoped),5", 2_000, only,
                ("VeloMediator", n => ScopedPublish(velo, new Contenders.VeloScoped10.Note5(), n)), ("Mediator 3.0.2", n => ScopedPublishMediator(mediator, new Contenders.MediatorScoped10.Note5(), n)),
                ("MediatR 12.5.0", n => ScopedPublishMediatR(mediatr, new Contenders.MediatR10.Note5(), n)));
        }

        foreach (var behaviors in new[] { 0, 3, 6 })
        {
            var velo = Contenders.VeloScoped10.Setup.Build(behaviors, ServiceLifetime.Transient);
            var veloScoped = Contenders.VeloScoped10.Setup.Build(behaviors, ServiceLifetime.Scoped);
            var mediator = Contenders.MediatorScoped10.Setup.Build(behaviors, ServiceLifetime.Transient);
            var mediatorScoped = Contenders.MediatorScoped10.Setup.Build(behaviors, ServiceLifetime.Scoped);
            var mediatr = Contenders.MediatR10.Setup.Build(behaviors, ServiceLifetime.Scoped, ServiceLifetime.Transient);
            Compare($"scoped,{behaviors}", 2_000, only,
                ("Direct", n => ScopedDirect(velo, n)), ("VeloMediator", n => ScopedVelo(velo, n)), ("VeloMediator (scoped behaviors)", n => ScopedVelo(veloScoped, n)),
                ("Mediator 3.0.2 (transient behaviors)", n => ScopedMediator(mediator, n)), ("Mediator 3.0.2 (scoped behaviors)", n => ScopedMediator(mediatorScoped, n)),
                ("MediatR 12.5.0", n => ScopedMediatR(mediatr, n)));
        }
    }

    private static void Compare(string scenario, int operations, string? only, params (string Name, Action<int> Run)[] contenders)
    {
        if (only is not null && !scenario.StartsWith(only, StringComparison.Ordinal))
        {
            return;
        }

        // Warm up in several steps with pauses, so that tiered compilation finishes in the background.
        for (var i = 0; i < 8; i++)
        {
            foreach (var c in contenders)
            {
                c.Run(operations);
            }

            Thread.Sleep(60);
        }

        var times = contenders.Select(_ => new double[Rounds]).ToArray();
        for (var round = 0; round < Rounds; round++)
        {
            for (var k = 0; k < contenders.Length; k++)
            {
                var c = (round + k) % contenders.Length; // rotate who goes first
                var start = Stopwatch.GetTimestamp();
                contenders[c].Run(operations);
                times[c][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
            }
        }

        for (var c = 0; c < contenders.Length; c++)
        {
            Array.Sort(times[c]);
            var before = GC.GetTotalAllocatedBytes(precise: true);
            contenders[c].Run(1000);
            var bytes = (GC.GetTotalAllocatedBytes(precise: true) - before) / 1000;
            Console.WriteLine(FormattableString.Invariant($"{scenario},{contenders[c].Name},{times[c][Rounds / 2]:F2},{times[c][Rounds / 10]:F2},{bytes}"));
        }
    }

    private static readonly Contenders.VeloSingleton10.Ping VeloPing = new();
    private static readonly Contenders.VeloSingleton500.Ping VeloPing500 = new();
    private static readonly Contenders.VeloScoped10.Ping VeloPingScoped = new();
    private static readonly Contenders.MediatorSingleton10.Ping MediatorPing = new();
    private static readonly Contenders.MediatorSingleton500.Ping MediatorPing500 = new();
    private static readonly Contenders.MediatorScoped10.Ping MediatorPingScoped = new();
    private static readonly Contenders.MediatR10.Ping MediatRPing = new();
    private static readonly Contenders.MediatR500.Ping MediatRPing500 = new();

    [MethodImpl(MethodImplOptions.NoInlining)] private static void Direct(Contenders.VeloSingleton10.PingHandler h, int n) { var p = VeloPing; for (var i = 0; i < n; i++) { _ = h.Handle(p, default).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Velo(ISender s, int n) { var p = VeloPing; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void VeloDirect(ISender s, int n) { var p = VeloPing; for (var i = 0; i < n; i++) { _ = Internal.DirectSend.Send<Contenders.VeloSingleton10.Ping, Contenders.VeloSingleton10.Pong>(s, p, default).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishDirect(IPublisher p, int n) { var note = new Contenders.VeloSingleton10.Note1(); for (var i = 0; i < n; i++) { Internal.DirectSend.Publish(p, note, default).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishDirect5(IPublisher p, int n) { var note = new Contenders.VeloSingleton10.Note5(); for (var i = 0; i < n; i++) { Internal.DirectSend.Publish(p, note, default).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Velo500(ISender s, int n) { var p = VeloPing500; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Mediator(Mediator.ISender s, int n) { var p = MediatorPing; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Mediator500(Mediator.ISender s, int n) { var p = MediatorPing500; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void MediatR(MediatR.ISender s, int n) { var p = MediatRPing; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void MediatR500(MediatR.ISender s, int n) { var p = MediatRPing500; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }

    private static async Task DirectAsync(Contenders.VeloSingleton10.PingAsyncHandler h, int n) { var p = new Contenders.VeloSingleton10.PingAsync(); for (var i = 0; i < n; i++) { await h.Handle(p, default); } }
    private static async Task VeloAsync(ISender s, int n) { var p = new Contenders.VeloSingleton10.PingAsync(); for (var i = 0; i < n; i++) { await s.Send(p); } }
    private static async Task MediatorAsync(Mediator.ISender s, int n) { var p = new Contenders.MediatorSingleton10.PingAsync(); for (var i = 0; i < n; i++) { await s.Send(p); } }
    private static async Task MediatRAsync(MediatR.ISender s, int n) { var p = new Contenders.MediatR10.PingAsync(); for (var i = 0; i < n; i++) { await s.Send(p); } }

    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedDirect(ServiceProvider p, int n) { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); _ = s.ServiceProvider.GetRequiredService<Contenders.VeloScoped10.PingHandler>().Handle(VeloPingScoped, default).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedVelo(ServiceProvider p, int n) { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); _ = s.ServiceProvider.GetRequiredService<ISender>().Send(VeloPingScoped).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedMediator(ServiceProvider p, int n) { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); _ = s.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(MediatorPingScoped).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedMediatR(ServiceProvider p, int n) { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); _ = s.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(MediatRPing).Result; } }

    [MethodImpl(MethodImplOptions.NoInlining)] private static void Publish<T>(IPublisher p, T note, int n) where T : INotification { for (var i = 0; i < n; i++) { var t = p.Publish(note); if (!t.IsCompletedSuccessfully) { t.GetAwaiter().GetResult(); } } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Publish<T>(Mediator.IPublisher p, T note, int n) where T : Mediator.INotification { for (var i = 0; i < n; i++) { var t = p.Publish(note); if (!t.IsCompletedSuccessfully) { t.GetAwaiter().GetResult(); } } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Publish<T>(MediatR.IPublisher p, T note, int n) where T : MediatR.INotification { for (var i = 0; i < n; i++) { var t = p.Publish(note); if (!t.IsCompletedSuccessfully) { t.GetAwaiter().GetResult(); } } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublish<T>(ServiceProvider p, T note, int n) where T : INotification { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediator<T>(ServiceProvider p, T note, int n) where T : Mediator.INotification { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<Mediator.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediatR<T>(ServiceProvider p, T note, int n) where T : MediatR.INotification { for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<MediatR.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
}
