using System.Diagnostics;

namespace VeloMediator.AddOns;

/// <summary>Runs all contenders in short turns within one process, so that interference on a shared machine hits all of them alike.</summary>
internal static class Turns
{
    public static async Task Compare(string scenario, int operations, int rounds, params (string Name, Func<Task> Run)[] contenders)
    {
        // Warm up in several steps with pauses, so that tiered compilation finishes in the background.
        for (var i = 0; i < 30; i++)
        {
            foreach (var (_, run) in contenders)
            {
                await Repeat(run, Math.Max(operations, 40));
            }

            await Task.Delay(40);
        }

        var times = contenders.Select(_ => new double[rounds]).ToArray();
        for (var round = 0; round < rounds; round++)
        {
            for (var k = 0; k < contenders.Length; k++)
            {
                var c = (round + k) % contenders.Length; // rotate who goes first
                var start = Stopwatch.GetTimestamp();
                await Repeat(contenders[c].Run, operations);
                times[c][round] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / operations;
            }
        }

        for (var c = 0; c < contenders.Length; c++)
        {
            Array.Sort(times[c]);
            var count = Math.Max(operations, 100);
            var before = GC.GetTotalAllocatedBytes(precise: true);
            await Repeat(contenders[c].Run, count);
            var bytes = (GC.GetTotalAllocatedBytes(precise: true) - before) / count;
            Print(scenario, contenders[c].Name, times[c][rounds / 2], bytes);
        }
    }

    public static void Print(string scenario, string name, double value, long bytes) => Console.WriteLine(FormattableString.Invariant($"{scenario};{name};{value:F1};{bytes}"));

    private static async Task Repeat(Func<Task> run, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await run();
        }
    }
}
