using System.Globalization;
using Microsoft.CodeAnalysis;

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
        { "VMED001", Module + "internal sealed record Get : IQuery<int>;" },
        { "VMED001", Module + "public sealed record Get : IQuery<int>;" + Host("m.AddModule<AppModule>();") },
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
        { "VMED009", AddBehavior("typeof(Extra<,,>)", $"public class Extra<Q, R, T> : IPipelineBehavior<Q, R> where Q : IRequest<R> {{ public ValueTask<R> Handle(Q q, {Next} }}") },
        { "VMED009", AddBehavior("typeof(Open<,>)", $"public abstract class Open<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> {{ public ValueTask<R> Handle(Q q, {Next} }}") },
        { "VMED009", Module.Replace("]", ", ModuleBehavior(typeof(string))]", StringComparison.Ordinal) },
        { "VMED009", AddBehavior("typeof(System.Collections.Generic.Dictionary<,>)", "") },
        { "VMED010", Valid[Module.Length..] },
        { "VMED011", Valid + Host("") },
        { "VMED012", Valid + Host("m.AddModule<AppModule>().AddBehavior(typeof(Audit<,>));") + " public interface IAuditable;" + Behavior("Audit", "IRequest<R>, IAuditable") },
        { "VMED012", Valid + Host("m.AddModule<AppModule>().AddBehavior(typeof(Only<,>));") + Behavior("Only", "ICommand<R>") },
        { "VMED013", "public record Lost(int Id);" + Caller("s.Send(new Lost(1), c)") },
        { "VMED013", Caller("s.Send(5, c)") },
        { "VMED014", Singleton("Db db") + "public class Db; static class Setup { static void Add(IServiceCollection s) => s.AddScoped<Db>(); }" },
        { "VMED014", Singleton("Db db") + "public class Db; static class Setup { static void Add(IServiceCollection s) => s.AddScoped(typeof(Db)); }" },
        { "VMED014", Singleton("Repository<int> r") + "public class Repository<T>; static class Setup { static void Add(IServiceCollection s) => s.AddScoped(typeof(Repository<>)); }" },
        { "VMED014", Singleton("Shop.Db db") + "namespace Microsoft.EntityFrameworkCore { public class DbContext; } namespace Shop { public class Db : Microsoft.EntityFrameworkCore.DbContext; }" },
        { "VMED014", Valid + Host("m.AddModule<AppModule>().AddBehavior(typeof(Keep<,>), ServiceLifetime.Singleton); s.AddScoped<Db>();") + "public class Db;" + Behavior("Keep", "IRequest<R>", "(Db db)", "_ = db; ") },
        { "VMED015", Valid + Sender("Outer", "Get", "s.Send(new Get(), c)") },
        { "VMED017", Query("await Task.Delay(1);") },
        { "VMED017", Query("await Work.Run();") + "static class Work { public static Task Run() => Task.CompletedTask; public static Task Run(CancellationToken c) => Task.CompletedTask; }" },
        { "VMED017", Behavior("Slow", "IRequest<R>", "", "System.Func<Task> f = async () => await Task.Delay(1); _ = f; ") },
        { "VMED018", Query("await db.SaveChangesAsync(c);") + Db },
        { "VMED018", Query("await Task.Yield(); db.SaveChanges();") + Db },
    };

    private const string Db = " public class Db { public Task SaveChangesAsync(CancellationToken c) => Task.CompletedTask; public void SaveChanges() { } }";

    private static string Host(string setup) => $" static class Host {{ static void Add(IServiceCollection s) => s.AddMediator(m => {{ {setup} }}); }}";

    private static string Behavior(string name, string constraint, string constructor = "", string body = "") =>
        $" public class {name}<Q, R>{constructor} : IPipelineBehavior<Q, R> where Q : {constraint} {{ public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) {{ {body}return next.Invoke(q, c); }} }}";

    private static string Caller(string call) => $"public class Caller {{ public async Task Call(ISender s, object o, IRequest<int> r, CancellationToken c) => await {call}; }}";

    private static string Singleton(string dependency) => Module + $"public sealed record Get : IQuery<int>; [HandlerLifetime(Lifetime.Singleton)] public sealed class GetHandler({dependency}) : IRequestHandler<Get, int> {{ public ValueTask<int> Handle(Get q, CancellationToken c) => new({dependency.Split(' ')[1]}.GetHashCode()); }} ";

    private static string Sender(string name, string sends, string call) =>
        $" public sealed record {name} : ICommand<int>; internal sealed class {name}Handler(ISender s) : IRequestHandler<{name}, int> {{ public async ValueTask<int> Handle({name} q, CancellationToken c) => await {call}; }} // {sends}\n";

    private static string Query(string body) => Module + $"public sealed record Get : IQuery<int>; public sealed class GetHandler{(body.Contains("db.", StringComparison.Ordinal) ? "(Db db)" : "")} : IRequestHandler<Get, int> {{ public async ValueTask<int> Handle(Get q, CancellationToken c) {{ {body} return 1; }} }}";

    public static TheoryData<string> Right =>
    [
        Valid,
        "public sealed record HandledElsewhere : IQuery<int>;",
        Module + "public sealed record HandledElsewhere : IQuery<int>;",
        Module + "public abstract record Base : IQuery<int>; public sealed record Get<T> : IQuery<T>;",
        Module + "public sealed record Get : IQuery<int>; public abstract class Base : IRequestHandler<Get, int> { public abstract ValueTask<int> Handle(Get q, CancellationToken c); } internal sealed class GetHandler : Base { public override ValueTask<int> Handle(Get q, CancellationToken c) => default; }",
        AddBehavior("typeof(Log<,>)", ""),
        AddBehavior("typeof(One<>)", "public class One<Q> : IPipelineBehavior<Q, int> where Q : IRequest<int> { public ValueTask<int> Handle(Q q, RequestPipeline<Q, int> next, CancellationToken c) => default; }"),
        AddBehavior("typeof(Swapped<,>)", $"public class Swapped<R, Q> : IPipelineBehavior<Q, R> where Q : IRequest<R> {{ public ValueTask<R> Handle(Q q, {Next} }}"),
        Valid + Host("m.AddModule<global::AppModule>().AddBehavior(typeof(Log<,>)).AddBehavior(typeof(Audit<,>));") + " public interface IAuditable; public sealed record Do : ICommand<int>, IAuditable; public sealed class DoHandler : IRequestHandler<Do, int> { public ValueTask<int> Handle(Do q, CancellationToken c) => default; }"
            + Behavior("Log", "IRequest<R>") + Behavior("Audit", "ICommand<R>, IAuditable"),
        "public sealed record Get : IQuery<int>;" + Caller("s.Send(new Get(), c)"),
        "public sealed record Get : IQuery<int>;" + Caller("s.Send((object)new Get(), c)"),
        "public record Message(int Id);" + Caller("s.Send(o, c)") + "public class Second { public ValueTask<object?> Call(ISender s, Message m) => s.Send(m); public ValueTask<int> Call(ISender s, IRequest<int> m) => s.Send(m); }",
        Singleton("Clock x") + "public class Clock; static class Setup { static void Add(IServiceCollection s) => s.AddSingleton<Clock>(); }",
        Singleton("Clock x").Replace("[HandlerLifetime(Lifetime.Singleton)]", "", StringComparison.Ordinal) + "public class Clock; static class Setup { static void Add(IServiceCollection s) => s.AddScoped<Clock>(); }",
        Query("await Task.Delay(1, c); await Task.Delay(1, CancellationToken.None); await Work.Run();") + "static class Work { public static Task Run() => Task.CompletedTask; public static Task Run(int x, CancellationToken c) => Task.CompletedTask; }",
        Query("System.Func<Task> f = static async () => await Task.Delay(1); await f();"),
        "public class Elsewhere { public async Task Run(CancellationToken c) => await Task.Delay(1); }",
        Query("await db.SaveChangesAsync(c);").Replace("IQuery", "ICommand", StringComparison.Ordinal) + Db,
        "public class Unrelated { public void AddBehavior(int x) { } void M(Unrelated u) => u.AddBehavior(1); }",
    ];

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task Wrong_use_is_reported_once(string id, string source) => Assert.Equal([id], (await Compiler.Analyze(source)).Select(static d => d.Id));

    [Theory]
    [MemberData(nameof(Right))]
    public async Task Correct_use_is_not_reported(string source) => Assert.Empty(await Compiler.Analyze(source));

    [Fact]
    public async Task A_circle_of_sends_is_reported_once()
    {
        var result = await Compiler.Analyze(Module + Sender("First", "Second", "s.Send(new Second(), c)") + Sender("Second", "First", "s.Send(new First(), c)"));
        Assert.Equal(["VMED015", "VMED015", "VMED016"], result.Select(static d => d.Id).Order());
        Assert.Contains("First -> Second -> First", result.Single(static d => d.Id == "VMED016").GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("internal", "", OutputKind.DynamicallyLinkedLibrary, true)]
    [InlineData("public", "", OutputKind.DynamicallyLinkedLibrary, false)]
    [InlineData("public", "static class P { static void Main() { } }", OutputKind.ConsoleApplication, true)]
    [InlineData("internal", "public class Caller { public ValueTask<int> Call(ISender s) => s.Send(new Get()); }", OutputKind.DynamicallyLinkedLibrary, false)]
    [InlineData("internal", "public class Caller { public ValueTask<object?> Call(ISender s, object o) => s.Send(o); }", OutputKind.DynamicallyLinkedLibrary, false)]
    public async Task A_request_that_nobody_can_send_is_a_hint(string access, string more, OutputKind kind, bool reported)
    {
        var result = await Compiler.Analyze(Compiler.Create("Test", [], [Valid.Replace("public sealed record", access + " sealed record", StringComparison.Ordinal) + more], kind));
        Assert.Equal(reported ? ["VMED019"] : [], result.Select(static d => d.Id));
    }

    [Fact]
    public async Task Diagnostics_point_at_the_declaration()
    {
        var diagnostic = Assert.Single(await Compiler.Analyze(Module + "internal sealed record Get : IQuery<int>;"));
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
