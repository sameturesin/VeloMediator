using System.Text;

namespace VeloMediator.Migration;

/// <summary>Finds the files of a solution on the disk.</summary>
internal static class Folder
{
    private static readonly string[] s_extensions = [".cs", ".csproj", ".props", ".targets", ".razor", ".cshtml"];
    private static readonly string[] s_skipped = ["bin", "obj", "node_modules", "packages"];

    private static (string Text, Encoding Encoding) Read(string path, Encoding encoding)
    {
        using var reader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        return (text, reader.CurrentEncoding);
    }

    private static (string Text, Encoding Encoding) ReadFile(string path)
    {
        try
        {
            return Read(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        }
        catch (DecoderFallbackException)
        {
            // An old file in a Windows code page. Latin-1 maps each byte to one character and back, so everything that is not changed stays.
            return Read(path, Encoding.Latin1);
        }
    }

    /// <summary>The texts with their encodings, by a path relative to the folder with slashes.</summary>
    public static Dictionary<string, (string Text, Encoding Encoding)> Read(string root)
    {
        Dictionary<string, (string, Encoding)> files = [];
        Read(new DirectoryInfo(root));
        return files;

        void Read(DirectoryInfo folder)
        {
            foreach (var file in folder.EnumerateFiles().Where(static f => s_extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && !f.Name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)))
            {
                files[Path.GetRelativePath(root, file.FullName).Replace('\\', '/')] = ReadFile(file.FullName);
            }

            // A link could lead out of the solution, or in a circle.
            foreach (var child in folder.EnumerateDirectories().Where(static d => !d.Name.StartsWith('.') && !s_skipped.Contains(d.Name, StringComparer.OrdinalIgnoreCase) && d.LinkTarget is null))
            {
                Read(child);
            }
        }
    }
}
