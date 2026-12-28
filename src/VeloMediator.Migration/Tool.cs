using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace VeloMediator.Migration;

/// <summary>The command line.</summary>
internal static class Tool
{
    private const string Usage = """
        Moves a solution from MediatR 12 to VeloMediator.

        velomediator-migrate [folder] [options]

          (no options)            Only shows what would change
          --write                 Changes the files. The folder must be in a Git repository without uncommitted changes
          --commands-and-queries  Turns IRequest into ICommand or IQuery when the name of the message ends with Command or Query
          --force                 Writes without looking at Git
        """;

    /// <returns>The exit code: 0, or 2 when nothing was done.</returns>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string[] known = ["--write", "--commands-and-queries", "--force"];
        var folders = args.Where(static a => !a.StartsWith('-')).ToArray();
        if (folders.Length > 1 || args.Any(a => a.StartsWith('-') && !known.Contains(a)))
        {
            output.WriteLine(Usage);
            return args is ["--help"] or ["-h"] ? 0 : 2;
        }

        var root = Path.GetFullPath(folders.FirstOrDefault() ?? ".");
        if (!Directory.Exists(root))
        {
            error.WriteLine($"The folder '{root}' does not exist.");
            return 2;
        }

        var write = args.Contains("--write");
        if (write && !args.Contains("--force") && !IsClean(root))
        {
            error.WriteLine("Nothing was changed. Commit your work first, so that you can review the changes and take them back. --force skips this check.");
            return 2;
        }

        var files = Folder.Read(root);
        var result = Migrator.Run(files.ToDictionary(static f => f.Key, static f => f.Value.Text), args.Contains("--commands-and-queries"));
        foreach (var path in result.Changed.Keys.Order(StringComparer.Ordinal))
        {
            output.WriteLine($"{(result.Added.Contains(path) ? "add   " : "change")} {path}");
            if (write)
            {
                File.WriteAllText(Path.Combine(root, path), result.Changed[path], files.TryGetValue(path, out var old) ? old.Encoding : new UTF8Encoding(false));
            }
        }

        if (result.Notes.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Left for you:");
            foreach (var note in result.Notes)
            {
                output.WriteLine($"  {note.Path}({note.Line}): {note.Text}");
            }
        }

        output.WriteLine();
        output.WriteLine(result.Changed.Count == 0 ? "Nothing to change."
            : write ? $"{result.Changed.Count} files were written. Build the solution next: the compiler finds what is missing. Then run your tests."
            : $"{result.Changed.Count} files would change. Add --write to change them.");
        return 0;
    }

    private static bool IsClean(string folder)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", ["status", "--porcelain"]) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var changes = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 && changes.Length == 0;
        }
        catch (Win32Exception)
        {
            return false; // Git is not installed.
        }
    }
}
