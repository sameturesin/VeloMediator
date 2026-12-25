using System.Runtime.CompilerServices;

namespace VeloMediator.Generator.Tests;

/// <summary>Compares generated code with a file next to the test. Set UPDATE_SNAPSHOTS=1 to accept a change, then review the diff.</summary>
internal static class Snapshot
{
    public static void Match(string actual, [CallerFilePath] string testFile = "", [CallerMemberName] string test = "")
    {
        var file = Path.Combine(Path.GetDirectoryName(testFile)!, "Snapshots", $"{test}.verified.txt");
        actual = actual.ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, actual);
        }

        Assert.True(File.Exists(file), $"No snapshot: {file}");
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), actual);
    }
}
