using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Benchmarks;

/// <summary>Registration, provider build, scope and first send in a new process. Scoped, three behaviors. run-cold.sh starts the processes.</summary>
internal static class ColdStart
{
    public static async Task Run(string library, int count, bool inHost)
    {
        // The container and the async machinery are the same for all, so they are loaded before the clock starts.
        await using (var warm = new ServiceCollection().AddScoped<object>().BuildServiceProvider())
        {
            using var scope = warm.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<object>();
        }

        if (inHost)
        {
            // Every ASP.NET Core application has loaded the diagnostics library of .NET before it adds a mediator.
            using var source = new ActivitySource("Host");
            using var meter = new Meter("Host");
            _ = source.HasListeners() || meter.CreateHistogram<double>("host", advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [1] }).Enabled;
        }

        await Task.Yield();
        var start = Stopwatch.GetTimestamp();
        await ((library, count) switch
        {
            ("Velo", 10) => Velo10(),
            ("Velo", 500) => Velo500(),
            ("Mediator", 10) => Mediator10(),
            ("Mediator", 500) => Mediator500(),
            ("MediatR", 10) => MediatR10(),
            _ => MediatR500(),
        });
        Console.WriteLine(Stopwatch.GetElapsedTime(start).TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture));
    }

    // Separate methods, so that only the assemblies of the measured library are loaded.
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task Velo10() { using var p = Contenders.VeloScoped10.Setup.Build(3, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<ISender>().Send(new Contenders.VeloScoped10.Ping()); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task Velo500() { using var p = Contenders.VeloScoped500.Setup.Build(3, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<ISender>().Send(new Contenders.VeloScoped500.Ping()); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task Mediator10() { using var p = Contenders.MediatorScoped10.Setup.Build(3, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(new Contenders.MediatorScoped10.Ping()); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task Mediator500() { using var p = Contenders.MediatorScoped500.Setup.Build(3, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<Mediator.ISender>().Send(new Contenders.MediatorScoped500.Ping()); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task MediatR10() { using var p = Contenders.MediatR10.Setup.Build(3, ServiceLifetime.Scoped, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new Contenders.MediatR10.Ping()); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static async Task MediatR500() { using var p = Contenders.MediatR500.Setup.Build(3, ServiceLifetime.Scoped, ServiceLifetime.Transient); using var s = p.CreateScope(); await s.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new Contenders.MediatR500.Ping()); }
}
