using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Csv;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Order;
using Perfolizer.Horology;

if (args is ["interleaved", ..])
{
    VeloMediator.Benchmarks.Interleaved.Run(args.ElementAtOrDefault(1));
    return;
}

if (args is ["cold", var library, var count, .. var rest])
{
    await VeloMediator.Benchmarks.ColdStart.Run(library, int.Parse(count, System.Globalization.CultureInfo.InvariantCulture), rest is ["host"]);
    return;
}

// Several launches: each one gets its own memory layout and JIT decisions, which differ more than the iterations of one launch.
// The median is shown because interference on a shared machine only ever makes a run slower.
var launches = int.TryParse(Environment.GetEnvironmentVariable("BENCH_LAUNCHES"), out var n) ? n : 5;
var config = ManualConfig.CreateEmpty()
    .AddColumnProvider(DefaultColumnProviders.Instance)
    .AddColumn(StatisticColumn.Median, StatisticColumn.Min)
    .AddLogger(ConsoleLogger.Default)
    .AddExporter(MarkdownExporter.GitHub, CsvExporter.Default)
    .AddDiagnoser(MemoryDiagnoser.Default)
    .WithOrderer(new DefaultOrderer(SummaryOrderPolicy.Declared))
    .AddJob(Job.Default.WithLaunchCount(launches).WithWarmupCount(6).WithIterationCount(8).WithIterationTime(TimeInterval.FromMilliseconds(100)));
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
