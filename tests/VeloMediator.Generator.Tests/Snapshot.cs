using System.Runtime.CompilerServices;

namespace VeloMediator.Generator.Tests;

/// <summary>Compares generated code with a file next to the test. Set UPDATE_SNAPSHOTS=1 to accept a change, then review the diff.</summary>
internal static class Snapshot
{
    public static void Match(string actual, [CallerFilePath] string testFile = "", [CallerMemberName] string test = "")
    {
        // The build copies the snapshots to the output. The path of the source is unknown in CI, where builds are deterministic.
        var file = Path.Combine(AppContext.BaseDirectory, "Snapshots", $"{test}.verified.txt");
        actual = actual.ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            var source = Path.Combine(Path.GetDirectoryName(testFile)!, "Snapshots");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, Path.GetFileName(file)), actual);
            return;
        }

        Assert.True(File.Exists(file), $"No snapshot: {file}");
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), actual);
    }
}
