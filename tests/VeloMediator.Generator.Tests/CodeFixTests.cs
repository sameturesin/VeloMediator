using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;
using VeloMediator.CodeFixes;

namespace VeloMediator.Generator.Tests;

public sealed class CodeFixTests
{
    private const string Module = "[MediatorModule] public sealed partial class AppModule; public sealed record Get : IQuery<int>; public sealed class GetHandler : IRequestHandler<Get, int> { public ValueTask<int> Handle(Get q, CancellationToken c) => default; }";

    [Fact]
    public Task Module_becomes_partial() => Check(
        "[MediatorModule] public sealed class M;",
        "[MediatorModule] public sealed partial class M;");

    [Theory]
    [InlineData("await Task.Delay(1);", "await Task.Delay(1, stop);")]
    [InlineData("await Work.Run(2);", "await Work.Run(2, token: stop);")]
    public Task Token_is_passed(string before, string after)
    {
        const string Work = " static class Work { public static Task Run(int x, int y = 0, CancellationToken token = default) => Task.CompletedTask; }";
        string Handler(string body) => $"[MediatorModule] public sealed partial class M; public sealed record Get : IQuery<int>; public sealed class H : IRequestHandler<Get, int> {{ public async ValueTask<int> Handle(Get q, CancellationToken stop) {{ {body} return 1; }} }}" + Work;
        return Check(Handler(before), Handler(after));
    }

    [Theory]
    [InlineData("m => m.AddBehavior(typeof(Log<,>))", "m => m.AddBehavior(typeof(Log<,>)).AddModule<Orders.AppModule>()")]
    [InlineData("m => { }", "m => { m.AddModule<Orders.AppModule>();\n}")]
    public Task Missing_module_is_added(string before, string after)
    {
        const string Log = " public sealed class Log<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }";
        string Host(string setup) => $"static class Host {{ static void Add(IServiceCollection s) => s.AddMediator({setup}); }}" + Log;
        return Check(Host(before), Host(after), Compiler.Project("Orders", true, [], "namespace Orders; " + Module));
    }

    /// <summary>Applies the fix for the only diagnostic, and checks that the result has none.</summary>
    private static async Task Check(string before, string after, params MetadataReference[] projects)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = Compiler.Create("Test", projects, [before]);
        var diagnostic = Assert.Single(await Compiler.Analyze(compilation));

        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithParseOptions(Compiler.Options).WithCompilationOptions(compilation.Options).WithMetadataReferences(compilation.References)
            .AddDocument("File0.cs", await compilation.SyntaxTrees[0].GetTextAsync(token));
        var actions = new List<CodeAction>();
        await new MediatorCodeFixProvider().RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), token));
        var operation = Assert.Single((await Assert.Single(actions).GetOperationsAsync(token)).OfType<ApplyChangesOperation>());
        var changed = operation.ChangedSolution.GetDocument(document.Id)!;
        var text = (await changed.GetTextAsync(token)).ToString();

        Assert.EndsWith(Normalize(after), Normalize(text), StringComparison.Ordinal);
        Assert.Empty(await Compiler.Analyze(Compiler.Create("Test", projects, [text])));

        static string Normalize(string code) => string.Concat(code.Where(static c => !char.IsWhiteSpace(c)));
    }
}
