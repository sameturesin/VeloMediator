using System.Globalization;

namespace VeloMediator.Generator.Tests;

public sealed class AnalyzerTests
{
    private const string Module = "[MediatorModule] public sealed partial class AppModule;\n";
    private const string Handle = "{ public ValueTask<int> Handle(Get q, CancellationToken c) => default; }";
    private const string Valid = Module + "public sealed record Get : IQuery<int>; internal sealed class GetHandler : IRequestHandler<Get, int> " + Handle;
    private const string Next = "RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c);";

    private static string AddBehavior(string argument, string declaration) =>
        $"{declaration}\nstatic class Host {{ static System.Type T => typeof(Log<,>); static void Add(IServiceCollection s) => s.AddMediator(m => m.AddBehavior({argument})); }}\n"
        + $"public class Log<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> {{ public ValueTask<R> Handle(Q q, {Next} }}";

    public static TheoryData<string, string> Wrong => new()
    {
        { "VMED001", Module + "public sealed record Get : IQuery<int>;" },
        { "VMED002", Valid + " internal sealed class OtherHandler : IRequestHandler<Get, int> " + Handle },
        { "VMED003", Module + "public sealed record Get : IQuery<int>; internal sealed class GetHandler : IRequestHandler<Get, string> { public ValueTask<string> Handle(Get q, CancellationToken c) => default; }" },
        { "VMED004", "public sealed record Get : IRequest<int>, IRequest<string>;" },
        { "VMED005", "public sealed record Get : IQuery<int>; static class Outer { private sealed class GetHandler : IRequestHandler<Get, int> " + Handle + " }" },
        { "VMED005", "public sealed record Get : IQuery<int>; file sealed class GetHandler : IRequestHandler<Get, int> " + Handle },
        { "VMED005", "public sealed record Get : IQuery<int>; internal sealed class GetHandler<T> : IRequestHandler<Get, int> " + Handle },
        { "VMED006", "[MediatorModule] public sealed class NotPartial;" },
        { "VMED006", "public static partial class Outer { [MediatorModule] public sealed partial class Nested; }" },
        { "VMED007", Valid + " [MediatorModule] public sealed partial class SecondModule;" },
        { "VMED008", AddBehavior("T", "") },
        { "VMED008", AddBehavior("typeof(Log<Get, int>)", "public sealed record Get : IQuery<int>;") },
        { "VMED009", AddBehavior("typeof(One<>)", $"public class One<Q> : IPipelineBehavior<Q, int> where Q : IRequest<int> {{ public ValueTask<int> Handle(Q q, RequestPipeline<Q, int> next, CancellationToken c) => default; }}") },
        { "VMED009", AddBehavior("typeof(Swapped<,>)", $"public class Swapped<R, Q> : IPipelineBehavior<Q, R> where Q : IRequest<R> {{ public ValueTask<R> Handle(Q q, {Next} }}") },
        { "VMED009", AddBehavior("typeof(System.Collections.Generic.Dictionary<,>)", "") },
    };

    public static TheoryData<string> Right =>
    [
        Valid,
        "public sealed record HandledElsewhere : IQuery<int>;",
        Module + "public abstract record Base : IQuery<int>; public sealed record Get<T> : IQuery<T>;",
        Module + "public sealed record Get : IQuery<int>; public abstract class Base : IRequestHandler<Get, int> { public abstract ValueTask<int> Handle(Get q, CancellationToken c); } internal sealed class GetHandler : Base { public override ValueTask<int> Handle(Get q, CancellationToken c) => default; }",
        AddBehavior("typeof(Log<,>)", ""),
        "public class Unrelated { public void AddBehavior(int x) { } void M(Unrelated u) => u.AddBehavior(1); }",
    ];

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task Wrong_use_is_reported_once(string id, string source) => Assert.Equal([id], (await Compiler.Analyze(source)).Select(static d => d.Id));

    [Theory]
    [MemberData(nameof(Right))]
    public async Task Correct_use_is_not_reported(string source) => Assert.Empty(await Compiler.Analyze(source));

    [Fact]
    public async Task Diagnostics_point_at_the_declaration()
    {
        var diagnostic = Assert.Single(await Compiler.Analyze(Module + "public sealed record Get : IQuery<int>;"));
        Assert.Equal("Get", diagnostic.Location.SourceTree!.ToString().Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [Fact]
    public void Every_diagnostic_has_a_turkish_text_a_page_and_a_release_note()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "VeloMediator.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        var releases = File.ReadAllText(Path.Combine(root, "src/VeloMediator.Generator/AnalyzerReleases.Unshipped.md")) + File.ReadAllText(Path.Combine(root, "src/VeloMediator.Generator/AnalyzerReleases.Shipped.md"));
        foreach (var d in new MediatorAnalyzer().SupportedDiagnostics)
        {
            var (english, turkish) = (d.MessageFormat.ToString(CultureInfo.GetCultureInfo("en")), d.MessageFormat.ToString(CultureInfo.GetCultureInfo("tr-TR")));
            Assert.NotEmpty(english);
            Assert.NotEqual(english, turkish);
            Assert.NotEqual(d.Title.ToString(CultureInfo.GetCultureInfo("en")), d.Title.ToString(CultureInfo.GetCultureInfo("tr-TR")));
            Assert.Equal(english.Count(static c => c == '{'), turkish.Count(static c => c == '{'));
            Assert.True(File.Exists(Path.Combine(root, "docs/diagnostics", d.Id + ".md")), d.Id);
            Assert.Contains(d.Id, releases, StringComparison.Ordinal);
        }
    }
}
