using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace VeloMediator.Generator.Tests;

internal static class Compiler
{
    public static readonly CSharpParseOptions Options = new(LanguageVersion.CSharp14);

    private static readonly MetadataReference[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static p => Path.GetFileNameWithoutExtension(p) is var name
                && (name is "netstandard" or "mscorlib" or "VeloMediator" or "VeloMediator.Abstractions"
                    || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions", StringComparison.Ordinal)))
            .Select(static p => MetadataReference.CreateFromFile(p)),
    ];

    private const string Usings = "using System.Threading; using System.Threading.Tasks; using Microsoft.Extensions.DependencyInjection; using VeloMediator;\n";

    public static CSharpCompilation Create(params string[] sources) => CSharpCompilation.Create(
        "Test",
        sources.Select(static (s, i) => Parse(s, i)),
        References,
        new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error,
            // The SDK turns this one off for every project: a library built against version 10 of a package may run with version 11.
            specificDiagnosticOptions: [new("CS1701", ReportDiagnostic.Suppress)]));

    public static SyntaxTree Parse(string source, int index) => CSharpSyntaxTree.ParseText(Usings + source, Options, $"File{index}.cs");

    public static CSharpGeneratorDriver Driver(bool track = false) => CSharpGeneratorDriver.Create(
        [new MediatorGenerator().AsSourceGenerator()], parseOptions: Options, driverOptions: new(default, trackIncrementalGeneratorSteps: track));

    /// <summary>Generates, and fails when the application together with the generated code does not compile without warnings.</summary>
    public static string Generate(params string[] sources)
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(Create(sources), out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(static d => d.Severity >= DiagnosticSeverity.Warning && d.Id != "CS8019"));
        return string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(static t => $"// ===== {Path.GetFileName(t.FilePath)}\n{t}"));
    }

    /// <summary>Runs the analyzer on the application with its generated code.</summary>
    public static async Task<ImmutableArray<Diagnostic>> Analyze(params string[] sources)
    {
        Driver().RunGeneratorsAndUpdateCompilation(Create(sources), out var output, out _, TestContext.Current.CancellationToken);
        var result = await output.WithAnalyzers([new MediatorAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(result, static d => d.Id == "AD0001");
        return result;
    }
}
