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
                ("Direct", n => Direct(direct, n)), ("VeloMediator", n => Velo(velo, n)), ("VeloMediator (type unknown)", n => VeloUnknown(velo, n)), ("VeloMediator (without interceptors)", n => Contenders.VeloSingleton10.Setup.SendAsLibrary(velo, VeloPing, n)), ("Mediator 3.0.2", n => Mediator(mediator, n)), ("Mediator 3.0.2 (concrete class)", n => MediatorConcrete((Contenders.MediatorSingleton10.Generated.Mediator)mediator, n)), ("MediatR 12.5.0", n => MediatR(mediatr, n)));
        }

        var velo500 = Contenders.VeloSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<ISender>();
        var mediator500 = Contenders.MediatorSingleton500.Setup.Build(0, ServiceLifetime.Singleton).GetRequiredService<Mediator.ISender>();
        var mediatr500 = Contenders.MediatR500.Setup.Build(0, ServiceLifetime.Singleton, ServiceLifetime.Singleton).GetRequiredService<MediatR.ISender>();
        Compare("singleton 500 messages,0", 20_000, only,
            ("VeloMediator", n => Velo500(velo500, n)), ("VeloMediator (type unknown)", n => VeloUnknown500(velo500, n)), ("VeloMediator (without interceptors)", n => Contenders.VeloSingleton500.Setup.SendAsLibrary(velo500, VeloPing500, n)), ("Mediator 3.0.2", n => Mediator500(mediator500, n)), ("MediatR 12.5.0", n => MediatR500(mediatr500, n)));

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
                ("VeloMediator", n => Publish1(velo, n)), ("VeloMediator (type unknown)", n => PublishUnknown1(velo, n)), ("Mediator 3.0.2", n => PublishMediator1(mediator, n)),
                ("MediatR 12.5.0", n => PublishMediatR1(mediatr, n)));
            Compare("publish to listeners (singleton),5", 5_000, only,
                ("VeloMediator", n => Publish5(velo, n)), ("VeloMediator (type unknown)", n => PublishUnknown5(velo, n)), ("Mediator 3.0.2", n => PublishMediator5(mediator, n)),
                ("MediatR 12.5.0", n => PublishMediatR5(mediatr, n)));
        }

        {
            var velo = Contenders.VeloScoped10.Setup.Build(0, ServiceLifetime.Transient);
            var mediator = Contenders.MediatorScoped10.Setup.Build(0, ServiceLifetime.Transient);
            var mediatr = Contenders.MediatR10.Setup.Build(0, ServiceLifetime.Scoped, ServiceLifetime.Transient);
            Compare("publish to listeners (scoped),1", 2_000, only,
                ("VeloMediator", n => ScopedPublish1(velo, n)), ("Mediator 3.0.2", n => ScopedPublishMediator1(mediator, n)),
                ("MediatR 12.5.0", n => ScopedPublishMediatR1(mediatr, n)));
            Compare("publish to listeners (scoped),5", 2_000, only,
                ("VeloMediator", n => ScopedPublish5(velo, n)), ("Mediator 3.0.2", n => ScopedPublishMediator5(mediator, n)),
                ("MediatR 12.5.0", n => ScopedPublishMediatR5(mediatr, n)));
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
    [MethodImpl(MethodImplOptions.NoInlining)] private static void VeloUnknown(ISender s, int n) { IRequest<Contenders.VeloSingleton10.Pong> p = VeloPing; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void VeloUnknown500(ISender s, int n) { IRequest<Contenders.VeloSingleton500.Pong> p = VeloPing500; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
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

    // Written out for each library and message, so that every library gets a call whose message type is known, as in an application.
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Publish1(IPublisher p, int n) { var note = new Contenders.VeloSingleton10.Note1(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublish1(ServiceProvider p, int n) { var note = new Contenders.VeloScoped10.Note1(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Publish5(IPublisher p, int n) { var note = new Contenders.VeloSingleton10.Note5(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublish5(ServiceProvider p, int n) { var note = new Contenders.VeloScoped10.Note5(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishMediator1(Mediator.IPublisher p, int n) { var note = new Contenders.MediatorSingleton10.Note1(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediator1(ServiceProvider p, int n) { var note = new Contenders.MediatorScoped10.Note1(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<Mediator.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishMediator5(Mediator.IPublisher p, int n) { var note = new Contenders.MediatorSingleton10.Note5(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediator5(ServiceProvider p, int n) { var note = new Contenders.MediatorScoped10.Note5(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<Mediator.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishMediatR1(MediatR.IPublisher p, int n) { var note = new Contenders.MediatR10.Note1(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediatR1(ServiceProvider p, int n) { var note = new Contenders.MediatR10.Note1(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<MediatR.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishMediatR5(MediatR.IPublisher p, int n) { var note = new Contenders.MediatR10.Note5(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void ScopedPublishMediatR5(ServiceProvider p, int n) { var note = new Contenders.MediatR10.Note5(); for (var i = 0; i < n; i++) { using var s = p.CreateScope(); s.ServiceProvider.GetRequiredService<MediatR.IPublisher>().Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishUnknown1(IPublisher p, int n) { INotification note = new Contenders.VeloSingleton10.Note1(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void PublishUnknown5(IPublisher p, int n) { INotification note = new Contenders.VeloSingleton10.Note5(); for (var i = 0; i < n; i++) { p.Publish(note).GetAwaiter().GetResult(); } }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void MediatorConcrete(Contenders.MediatorSingleton10.Generated.Mediator s, int n) { var p = MediatorPing; for (var i = 0; i < n; i++) { _ = s.Send(p).Result; } }
}
