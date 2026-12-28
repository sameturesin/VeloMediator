using System.Diagnostics;
using System.Text;
using Xunit;

namespace VeloMediator.Migration.Tests;

public sealed class ToolTests : IDisposable
{
    private const string Before = "using MediatR;\r\n\r\npublic sealed record Get : IRequest<int>; // Çağrı\r\n";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("velomediator");

    public ToolTests()
    {
        Write("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"MediatR\" Version=\"12.5.0\" />\n  </ItemGroup>\n</Project>\n", new UTF8Encoding(false));
        Write("Get.cs", Before, new UTF8Encoding(true));
    }

    public void Dispose()
    {
        foreach (var file in _folder.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.IsReadOnly = false; // Git protects its objects, and Windows does not delete such files.
        }

        _folder.Delete(recursive: true);
    }

    [Fact]
    public void Nothing_is_written_without_the_option()
    {
        var (code, output) = Run();
        Assert.Equal(0, code);
        Assert.Contains("change Get.cs", output, StringComparison.Ordinal);
        Assert.Contains("2 files would change", output, StringComparison.Ordinal);
        Assert.Equal(Before, File.ReadAllText(PathOf("Get.cs")));
    }

    [Fact]
    public void A_folder_without_Git_or_with_open_changes_is_not_written()
    {
        // The folder for temporary files could itself be in a repository; there the new files are open changes.
        AssertRefused();
        Git("init", "-q");
        AssertRefused();
        Commit();
        File.AppendAllText(PathOf("Get.cs"), "// open");
        AssertRefused();
        Commit();
        Assert.Equal(0, Run("--write").Code);
        Assert.Contains("using VeloMediator;", File.ReadAllText(PathOf("Get.cs")), StringComparison.Ordinal);

        void AssertRefused()
        {
            var (code, output) = Run("--write");
            Assert.Equal(2, code);
            Assert.Contains("Commit your work first", output, StringComparison.Ordinal);
            Assert.Contains("using MediatR;", File.ReadAllText(PathOf("Get.cs")), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Encodings_and_line_ends_stay()
    {
        Write("NoMark.cs", Before, new UTF8Encoding(false));
        Write("Wide.cs", Before, Encoding.Unicode);

        // "Ş" in Windows-1254 is 0xDE, which is no valid UTF-8 here.
        byte[] old = [.. "using MediatR;\r\n// "u8, 0xDE, .. "\r\npublic sealed record Old : IRequest<int>;\r\n"u8];
        File.WriteAllBytes(PathOf("Old.cs"), old);
        Assert.Equal(0, Run("--write", "--force").Code);

        var after = Before.Replace("MediatR", "VeloMediator", StringComparison.Ordinal);
        AssertBytes("Get.cs", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(after)]);
        AssertBytes("NoMark.cs", Encoding.UTF8.GetBytes(after));
        AssertBytes("Wide.cs", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(after)]);
        AssertBytes("Old.cs", [.. "using VeloMediator;\r\n// "u8, 0xDE, .. "\r\npublic sealed record Old : IRequest<int>;\r\n"u8]);

        void AssertBytes(string name, byte[] expected) => Assert.Equal(expected, File.ReadAllBytes(PathOf(name)));
    }

    [Fact]
    public void Output_folders_and_generated_files_are_left_alone()
    {
        foreach (var name in new[] { "obj/A.cs", "bin/A.cs", ".cache/A.cs", "A.g.cs" })
        {
            Write(name, Before, new UTF8Encoding(false));
        }

        var (_, output) = Run();
        Assert.DoesNotContain("A.cs", output, StringComparison.Ordinal);
        Assert.DoesNotContain("A.g.cs", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Directives_of_Razor_files_are_changed_and_code_is_reported()
    {
        Write("Page.razor", "@using MediatR\r\n@inject MediatR.IMediator Mediator\n@code { MediatR.Unit u; }\n", new UTF8Encoding(false));
        var (_, output) = Run("--write", "--force");
        Assert.Equal("@using VeloMediator\r\n@inject VeloMediator.IMediator Mediator\n@code { MediatR.Unit u; }\n", File.ReadAllText(PathOf("Page.razor")));
        Assert.Contains("Page.razor(3): The code of Razor files is not rewritten.", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Wrong_arguments_change_nothing()
    {
        Assert.Equal(2, Run("--wirte").Code);
        var error = new StringWriter();
        Assert.Equal(2, Tool.Run([PathOf("missing")], TextWriter.Null, error));
        Assert.Contains("does not exist", error.ToString(), StringComparison.Ordinal);
        var help = new StringWriter();
        Assert.Equal(0, Tool.Run(["--help"], help, TextWriter.Null));
        Assert.Contains("--commands-and-queries", help.ToString(), StringComparison.Ordinal);
    }

    private (int Code, string Output) Run(params string[] options)
    {
        var output = new StringWriter();
        return (Tool.Run([_folder.FullName, .. options], output, output), output.ToString());
    }

    private string PathOf(string name) => Path.Combine(_folder.FullName, name);

    private void Write(string name, string text, Encoding encoding)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name))!);
        File.WriteAllText(PathOf(name), text, encoding);
    }

    private void Commit()
    {
        Git("add", ".");
        Git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-qm", "test");
    }

    private void Git(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["-c", "core.autocrlf=false", "-c", "core.safecrlf=false", .. arguments]) { WorkingDirectory = _folder.FullName })!;
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
    }
}
