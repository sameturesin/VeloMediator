using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using VeloMediator;
using VeloMediator.Generator;

var failures = 0;
void Check(string name, bool ok, string detail = "") { if (!ok) failures++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} {detail}"); }

var options = new CSharpParseOptions(LanguageVersion.CSharp14);
var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(':')
    .Where(p => Path.GetFileName(p) is var f && (f.StartsWith("System.") || f.StartsWith("Microsoft.Extensions") || f is "netstandard.dll" or "VeloMediator.Prototype.dll"))
    .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

CSharpCompilation Compile(string name, string[] sources, params MetadataReference[] more) => CSharpCompilation.Create(name,
    sources.Select((s, i) => CSharpSyntaxTree.ParseText("using VeloMediator; using System.Threading; using System.Threading.Tasks;\n" + s, options, $"{name}{i}.cs")),
    [.. platform, .. more], new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
(Compilation Output, string[] Ids) Run(CSharpCompilation c)
{
    CSharpGeneratorDriver.Create([new MediatorGenerator().AsSourceGenerator()], parseOptions: options).RunGeneratorsAndUpdateCompilation(c, out var output, out var diagnostics);
    var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    foreach (var e in errors) Console.WriteLine("  " + e);
    return (output, [.. diagnostics.Select(d => d.Id), .. errors.Select(e => e.Id)]);
}
MetadataReference Emit(Compilation c, bool referenceAssembly)
{
    using var s = new MemoryStream();
    var r = c.Emit(s, options: new(metadataOnly: referenceAssembly, includePrivateMembers: !referenceAssembly));
    if (!r.Success) throw new(string.Join("\n", r.Diagnostics));
    return MetadataReference.CreateFromImage(s.ToArray());
}

const string Kernel = """
    namespace K; public interface IAuditable;
    public sealed class Audit<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R>, IAuditable { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> n, CancellationToken c) => n.Invoke(q, c); }
    public sealed class Log<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> n, CancellationToken c) => n.Invoke(q, c); }
    """;
string Module(string attributes) => $$"""
    namespace M; [MediatorModule{{attributes}}] public sealed partial class MyModule;
    internal sealed record Secret : IQuery<int>, K.IAuditable;
    internal sealed class SecretHandler : IRequestHandler<Secret, int> { public ValueTask<int> Handle(Secret s, CancellationToken c) => new(1); }
    """;
string Host(string body) => $$"""namespace H; static class P { static void Main2() { new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddMediator(m => { {{body}} }); } }""";

var kernel = Emit(Compile("K", [Kernel]), true);
foreach (var refAssembly in new[] { false, true })
{
    var kind = refAssembly ? "(reference assembly)" : "(full assembly)";
    var plain = Emit(Run(Compile("M", [Module("")], kernel)).Output, refAssembly);
    var declared = Emit(Run(Compile("M", [Module(", ModuleBehavior(typeof(K.Audit<,>))")], kernel)).Output, refAssembly);
    var ids = Run(Compile("H", [Host("m.AddBehavior(typeof(K.Log<,>));")], kernel, plain)).Ids;
    Check("module not added is reported " + kind, ids is ["VMED010"], string.Join(",", ids));
    ids = Run(Compile("H", [Host("m.AddModule<M.MyModule>(); m.AddBehavior(typeof(K.Log<,>));")], kernel, plain)).Ids;
    Check("unconstrained behavior needs nothing from the module " + kind, ids.Length == 0, string.Join(",", ids));
    ids = Run(Compile("H", [Host("m.AddModule<M.MyModule>(); m.AddBehavior(typeof(K.Audit<,>));")], kernel, plain)).Ids;
    Check("constrained behavior on internal message is an error " + kind, ids is ["VMED011"], string.Join(",", ids));
    ids = Run(Compile("H", [Host("m.AddModule<M.MyModule>(); m.AddBehavior(typeof(K.Audit<,>));")], kernel, declared)).Ids;
    Check("[ModuleBehavior] resolves it " + kind, ids.Length == 0, string.Join(",", ids));
    ids = Run(Compile("H", [Host("m.AddModule<M.MyModule>(); var t = typeof(K.Log<,>); m.AddBehavior(t);")], kernel, plain)).Ids;
    Check("behavior type that is not a literal is an error " + kind, ids is ["VMED012"], string.Join(",", ids));
}

// Incrementality: an unrelated edit must not produce output again.
var module = Emit(Run(Compile("M", [Module("")], kernel)).Output, true);
var before = Compile("H", [Host("m.AddModule<M.MyModule>(); m.AddBehavior(typeof(K.Log<,>));"), "class Unrelated { }"], kernel, module);
GeneratorDriver driver = CSharpGeneratorDriver.Create([new MediatorGenerator().AsSourceGenerator()], parseOptions: options, driverOptions: new(default, trackIncrementalGeneratorSteps: true));
driver = driver.RunGenerators(before);
var after = before.ReplaceSyntaxTree(before.SyntaxTrees[1], CSharpSyntaxTree.ParseText("class Unrelated { int x; }", options, "H1.cs"));
var result = driver.RunGenerators(after).GetRunResult().Results[0];
var outputs = result.TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
Check("unrelated edit: every output is cached", outputs.Length > 0 && outputs.All(r => r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged), string.Join(",", outputs));
Check("unrelated edit: composition model is unchanged", result.TrackedSteps["Composition"].SelectMany(s => s.Outputs).All(o => o.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached));
var changed = before.ReplaceSyntaxTree(before.SyntaxTrees[0], CSharpSyntaxTree.ParseText("using VeloMediator;" + Host("m.AddModule<M.MyModule>();"), options, "H0.cs"));
Check("control: a related edit does produce output", driver.RunGenerators(changed).GetRunResult().Results[0].TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs).Any(o => o.Reason is IncrementalStepRunReason.Modified or IncrementalStepRunReason.Removed)
    || driver.RunGenerators(changed).GetRunResult().GeneratedTrees.Length == 0);
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
_ = typeof(IMediatorModule);
return failures;
