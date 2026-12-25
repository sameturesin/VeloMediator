using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace VeloMediator.Generator.Tests;

internal static class Compiler
{
    public static readonly CSharpParseOptions Options = new(LanguageVersion.CSharp14);

    /// <summary>What the property VeloMediatorInterceptors changes.</summary>
    public static readonly CSharpParseOptions WithInterceptors = Options.WithFeatures([new("InterceptorsNamespaces", "Other;VeloMediator.Generated")]);

    private static readonly MetadataReference[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static p => Path.GetFileNameWithoutExtension(p) is var name
                && (name is "netstandard" or "mscorlib" or "VeloMediator" or "VeloMediator.Abstractions"
                    || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions", StringComparison.Ordinal)))
            .Select(static p => MetadataReference.CreateFromFile(p)),
    ];

    private const string Usings = "using System.Threading; using System.Threading.Tasks; using Microsoft.Extensions.DependencyInjection; using VeloMediator;\n";

    public static CSharpCompilation Create(params string[] sources) => Create("Test", [], sources);

    public static CSharpCompilation Create(string name, MetadataReference[] projects, string[] sources, OutputKind kind = OutputKind.DynamicallyLinkedLibrary) => CSharpCompilation.Create(
        name,
        sources.Select(static (s, i) => Parse(s, i)),
        [.. References, .. projects],
        new(kind, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error,
            // The SDK turns this one off for every project: a library built against version 10 of a package may run with version 11.
            specificDiagnosticOptions: [new("CS1701", ReportDiagnostic.Suppress)]));

    public static SyntaxTree Parse(string source, int index, CSharpParseOptions? options = null) => CSharpSyntaxTree.ParseText(Usings + source, options ?? Options, $"File{index}.cs");

    public static CSharpGeneratorDriver Driver(bool track = false, CSharpParseOptions? options = null, bool map = false) => CSharpGeneratorDriver.Create(
        [new MediatorGenerator().AsSourceGenerator()], parseOptions: options ?? Options, optionsProvider: map ? new MapIsOn() : null, driverOptions: new(default, trackIncrementalGeneratorSteps: track));

    /// <summary>Generates, and fails when the application together with the generated code does not compile without warnings.</summary>
    public static string Generate(params string[] sources) => Generate(Create(sources));

    public static string Generate(CSharpCompilation compilation, bool map = false)
    {
        var driver = Driver(options: (CSharpParseOptions)compilation.SyntaxTrees[0].Options, map: map).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(static d => d.Severity >= DiagnosticSeverity.Warning && d.Id != "CS8019"));
        return string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(static t => $"// ===== {Path.GetFileName(t.FilePath)}\n{t}"));
    }

    /// <summary>Compiles a project with its generated code, so that another one can reference it.</summary>
    /// <param name="asReferenceAssembly">As the SDK does by default: without method bodies and private members.</param>
    public static MetadataReference Project(string name, bool asReferenceAssembly, MetadataReference[] projects, params string[] sources)
    {
        Driver(map: name == "Orders").RunGeneratorsAndUpdateCompilation(Create(name, projects, sources), out var output, out _, TestContext.Current.CancellationToken);
        using var stream = new MemoryStream();
        var result = output.Emit(stream, options: new(metadataOnly: asReferenceAssembly, includePrivateMembers: !asReferenceAssembly), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    /// <summary>Runs the analyzer on the application with its generated code.</summary>
    public static Task<ImmutableArray<Diagnostic>> Analyze(params string[] sources) => Analyze(Create(sources));

    public static async Task<ImmutableArray<Diagnostic>> Analyze(CSharpCompilation compilation)
    {
        Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        var result = await output.WithAnalyzers([new MediatorAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(result, static d => d.Id == "AD0001");
        return result;
    }

    /// <summary>What the property VeloMediatorMessageMap changes.</summary>
    private sealed class MapIsOn : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values();

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Values : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
                => (value = key == "build_property.VeloMediatorMessageMap" ? "true" : null) is not null;
        }
    }
}
