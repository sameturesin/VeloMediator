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
        { "VMED001", Module + "internal sealed record List : IStreamQuery<int>;" },
        { "VMED002", Module + ListHandler("A") + ListHandler("B") + "public sealed record List : IStreamQuery<int>;" },
        { "VMED005", Event + "static class Outer { private sealed class Listener : INotificationHandler<Placed> " + Listen + " }" },
        { "VMED010", Event + Listener("Placed") },
        { "VMED012", Valid + Host("m.AddModule<AppModule>().AddBehavior(typeof(Note<>));") + NoteBehavior },
        { "VMED013", Event + Caller("s.Send(new Placed(), c)") },
        { "VMED013", "public sealed record List : IStreamQuery<int>;" + Caller("s.Send(new List(), c)") },
        { "VMED017", Event + "public class Listener : INotificationHandler<Placed> { public async ValueTask Handle(Placed n, CancellationToken c) => await Task.Delay(1); }".Insert(0, Module) },
        { "VMED018", Query("await db.SaveChangesAsync(c);") + Db },
        { "VMED021", "public sealed record Wrong; public class Publisher { public ValueTask Go(IPublisher p, CancellationToken c) => p.Publish(new Wrong(), c); }" },
        { "VMED021", "public sealed record Get : IQuery<int>; public class Publisher { public ValueTask Go(IMediator p, CancellationToken c) => p.Publish(new Get(), c); }" },
        { "VMED022", Module + "internal sealed record Placed : INotification;" },
        { "VMED022", Module + Event + Host("m.AddModule<AppModule>();") },
        { "VMED023", Module + "public abstract record Placed : INotification;" + Listener("Placed") },
        { "VMED023", Module + Listener("INotification") },
        { "VMED024", "public sealed record Both : IQuery<int>, INotification;" },
        { "VMED024", "public sealed record Both : IQuery<int>, IStreamQuery<int>;" },
        { "VMED018", Query("await Task.Yield(); db.SaveChanges();") + Db },
        { "VMED025", Marked("[RequirePermission(\"x\")]") + Host("m.AddModule<AppModule>();") },
        { "VMED025", Marked("[RequirePermission(\"x\")]") + Host("m.AddModule<AppModule>().AddBehavior(typeof(Check<,>));") + Honoring("Check", "RequirePermission", "ICommand<R>") + Command },
        { "VMED025", Module + "[RequirePermission(\"x\")] public abstract record Base; public sealed record Get : Base, IQuery<int>; public sealed class GetHandler : IRequestHandler<Get, int> " + Handle + Host("m.AddModule<AppModule>();") },
        { "VMED025", Module + "[RequirePermission(\"x\")] " + Event + Listener("Placed") + Host("m.AddModule<AppModule>();") },
        { "VMED026", Marked(CachedWell, Key) + Host("m.AddModule<AppModule>();") },
        { "VMED026", Marked("[InvalidatesCache(\"x\")]").Replace("IQuery", "ICommand", StringComparison.Ordinal) + Host("m.AddModule<AppModule>();") },
        { "VMED026", Marked("[RequireFeature(\"beta\")]") + Host("m.AddModule<AppModule>();") },
        { "VMED026", Marked("[CircuitBreaker(\"bank\")]") + Host("m.AddModule<AppModule>();") },
        { "VMED026", Marked("[Resilience(Retries = 1)]") + Host("m.AddModule<AppModule>();") },
        { "VMED027", "[Cached(CacheScope.User)] public sealed record Get : IQuery<int>;" },
        { "VMED027", "[Cached(CacheScope.User)] public sealed record Get : ICommand<int>, ICacheKey { public string CacheKey => \"\"; }" },
        { "VMED027", "[Cached(CacheScope.User)] public sealed record Get : IStreamQuery<int>, ICacheKey { public string CacheKey => \"\"; }" },
        { "VMED028", "[Cached(CacheScope.User)] public sealed record Get(int A, int B) : IQuery<int>, ICacheKey { public string CacheKey => $\"{A}\"; }" },
        { "VMED028", "[Cached(CacheScope.User)] public sealed class Get : IQuery<int>, ICacheKey { public int A { get; init; } string ICacheKey.CacheKey { get { return \"\"; } } }" },
        { "VMED029", Marked("[RequirePermission(\"x\")] " + CachedWell, Key) + Honoring("Check", "RequirePermission") + Honoring("Cache", "Cached") + Host("m.AddModule<AppModule>().AddBehavior(typeof(Cache<,>)).AddBehavior(typeof(Check<,>));") },
        { "VMED031", "public sealed class Result : IFailureResult<Result> { public static Result FromFailure(Failure f) => new(); }" },
        { "VMED032", "[NotificationStrategy(PublishStrategy.Background)] public sealed record Placed : IDomainEvent;" },
        { "VMED032", "[NotificationStrategy(PublishStrategy.Parallel)] public sealed record Placed : IDomainEvent;" },
        { "VMED033", "public sealed record Placed : IOutboxMessage;" },
        { "VMED033", "[MessageName(\"a\")] public record Base : IOutboxMessage; public sealed record Placed : Base;" },
        { "VMED034", OutboxMessage + "public class Publisher { public ValueTask Go(IPublisher p, CancellationToken c) => p.Publish(new Placed(), c); }" },
        { "VMED034", OutboxMessage + "public class Publisher { public ValueTask Go(IMediator p, Placed m, CancellationToken c) => p.Publish(m, c); }" },
        { "VMED035", Valid + Pay("ICommand") + Host("m.AddModule<AppModule>();") },
        { "VMED035", Valid + Pay("IQuery") + Once + Host("m.AddModule<AppModule>().AddBehavior(typeof(Log<,>)).AddBehavior(typeof(Once<,>));") + Behavior("Log", "IRequest<R>") + " [AllowEveryone] public sealed record Do(string IdempotencyKey) : ICommand<int>, IIdempotent; public sealed class DoHandler : IRequestHandler<Do, int> { public ValueTask<int> Handle(Do q, CancellationToken c) => default; }" },
        { "VMED005", Generic + "internal sealed class All<T> : INotificationHandler<Made<T>>" + HandleMade },
        { "VMED005", Generic + "public interface INobody; internal sealed class All<T> : INotificationHandler<Made<T>> where T : INobody" + HandleMade },
        { "VMED005", Generic + "internal sealed class All<T> : INotificationHandler<Made<T>> where T : System.IEquatable<T>" + HandleMade },
        { "VMED037", Generic + "public interface INobody; public sealed class All<T> : INotificationHandler<Made<T>> where T : INobody" + HandleMade },
        { "VMED036", Generic.Replace("]", ", ModuleHandler(typeof(All<>))]", StringComparison.Ordinal) + "internal sealed class All<T> : INotificationHandler<Made<T>> where T : IEntity" + HandleMade },
        { "VMED036", Valid.Replace("[MediatorModule]", "[MediatorModule, ModuleHandler(typeof(GetHandler))]", StringComparison.Ordinal) },
        { "VMED002", Generic + "internal sealed class A<T> : IRequestHandler<Get<T>, int> where T : IEntity" + HandleGet + "internal sealed class B<T> : IRequestHandler<Get<T>, int> where T : IEntity" + HandleGet },
        { "VMED001", Generic + "internal sealed class A<T> : IRequestHandler<Get<T>, int> where T : IEntity" + HandleGet + Host("m.AddModule<AppModule>();") + Caller("s.Send(new Get<string>(), c)") },
        { "VMED001", Generic.Replace("public sealed record Get<T>", "internal sealed record Get<T>", StringComparison.Ordinal) + Caller("s.Send(new Get<Order>(), c)") },
        { "VMED022", Generic + Host("m.AddModule<AppModule>();") + "public class Publisher { public ValueTask Go(IPublisher p, CancellationToken c) => p.Publish(new Made<Order>(), c); }" },
        { "VMED010", Generic[Module.Length..] + "public sealed class Bill : IEntity; internal sealed class All<T> : INotificationHandler<Made<T>> where T : IEntity" + HandleMade },
        { "VMED014", Generic + "public sealed class Bill : IEntity; public class Db; [HandlerLifetime(Lifetime.Singleton)] internal sealed class All<T>(Db db) : INotificationHandler<Made<T>> where T : IEntity" + HandleMade.Replace("=> default", "=> db is null ? default : default", StringComparison.Ordinal) + "static class Setup { static void Add(IServiceCollection s) => s.AddScoped<Db>(); }" },
        { "VMED025", Generic.Replace("public sealed record Get<T>", "[RequirePermission(\"x\")] public sealed record Get<T>", StringComparison.Ordinal) + "public sealed class Bill : IEntity; internal sealed class A<T> : IRequestHandler<Get<T>, int> where T : IEntity" + HandleGet + Host("m.AddModule<AppModule>();") },
    };

    private const string Generic = Module + "public interface IEntity; public sealed class Order : IEntity; public sealed record Made<T> : INotification; public sealed record Get<T> : IQuery<int>; ";
    private const string HandleGet = " { public ValueTask<int> Handle(Get<T> q, CancellationToken c) => default; }";
    private const string HandleMade = " { public ValueTask Handle(Made<T> q, CancellationToken c) => default; }";

    private const string OutboxMessage = "[MessageName(\"placed.v1\")] public sealed record Placed : IOutboxMessage; ";

    private static readonly string Once = Honoring("Once", "IIdempotent", "ICommand<R>, IIdempotent").Replace("IIdempotentAttribute", "IIdempotent", StringComparison.Ordinal);

    private static string Pay(string kind) => $" public sealed record Pay(string IdempotencyKey) : {kind}<int>, IIdempotent; public sealed class PayHandler : IRequestHandler<Pay, int> {{ public ValueTask<int> Handle(Pay q, CancellationToken c) => default; }}";

    private const string CachedWell = "[Cached(CacheScope.Everyone)]";
    private const string Key = " { public string CacheKey => \"\"; }";
    private const string Command = " public sealed record Do : ICommand<int>; public sealed class DoHandler : IRequestHandler<Do, int> { public ValueTask<int> Handle(Do q, CancellationToken c) => default; }";

    private static string Marked(string attributes, string body = "") => Valid.Replace("public sealed record Get : IQuery<int>;", $"{attributes} public sealed record Get : IQuery<int>{(body.Length > 0 ? ", ICacheKey" + body : ";")}", StringComparison.Ordinal);

    private static string Honoring(string name, string attribute, string constraint = "IRequest<R>") => $" [Honors(typeof({attribute}Attribute))]" + Behavior(name, constraint);

    private const string Event = "public sealed record Placed : INotification;";
    private const string Listen = "{ public ValueTask Handle(Placed n, CancellationToken c) => default; }";
    private const string NoteBehavior = " public class Note<N> : INotificationBehavior<N> where N : INotification { public ValueTask Handle(N n, NotificationPipeline<N> next, CancellationToken c) => next.Invoke(n, c); }";

    private static string Listener(string notification, string name = "Listener") => $" internal sealed class {name} : INotificationHandler<{notification}> {Listen.Replace("Placed", notification, StringComparison.Ordinal)}";

    private static string ListHandler(string name) => $"internal sealed class {name} : IStreamQueryHandler<List, int> {{ public System.Collections.Generic.IAsyncEnumerable<int> Handle(List q, CancellationToken c) => throw new System.NotSupportedException(); }}";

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
        Module + Event + Listener("Placed") + Listener("Placed", "Second"),
        Module + "public sealed record Placed<T>(T Item) : INotification;" + Listener("Placed<int>"),
        Module + Event + Host("m.AddModule<AppModule>().AddBehavior(typeof(Note<>));") + Listener("Placed") + NoteBehavior,
        Valid + Event + "internal sealed class Listener(ISender s) : INotificationHandler<Placed> { public async ValueTask Handle(Placed n, CancellationToken c) => await s.Send(new Get(), c); }",
        "public record Message; public class Publisher { public ValueTask Go(IPublisher p, Message m, object o) { _ = p.Publish(o); return p.Publish(m); } }",
        "public class Elsewhere { public async Task Run(CancellationToken c) => await Task.Delay(1); }",
        Query("await db.SaveChangesAsync(c);").Replace("IQuery", "ICommand", StringComparison.Ordinal) + Db,
        Marked("[RequirePermission(\"x\")] " + CachedWell, Key) + Honoring("Check", "RequirePermission") + Honoring("Cache", "Cached") + Host("m.AddModule<AppModule>().AddBehavior(typeof(Check<,>)).AddBehavior(typeof(Cache<,>));"),
        Marked("[RequirePermission(\"x\")]"),
        "[RequirePermission(\"x\"), InvalidatesCache(\"x\")] public sealed record Elsewhere : ICommand<int>;",
        "[Cached(CacheScope.User)] public sealed record Get(int A, int B) : IQuery<int>, ICacheKey { public string CacheKey => $\"{A}|{B}\"; public int Sum => A + B; public static int Count { get; set; } internal int Hidden { get; init; } }",
        "[Cached(CacheScope.User)] public sealed record Get(int A) : IQuery<int>, ICacheKey { public string CacheKey => ToString(); }",
        "[Cached(CacheScope.User)] public sealed record Get(int A) : IQuery<int>, ICacheKey { public string CacheKey => $\"{this}\"; }",
        "public sealed class Result : IFailureResult<Result>, IHasFailure { public Failure? Failure => null; public static Result FromFailure(Failure f) => new(); }",
        "public sealed record Placed : IDomainEvent; [NotificationStrategy(PublishStrategy.SequentialContinueOnError)] public sealed record Paid : IDomainEvent; [NotificationStrategy(PublishStrategy.Background)] public sealed record Other : INotification;",
        OutboxMessage + "public abstract record Base : IOutboxMessage; public class Publisher { public ValueTask Go(IPublisher p, CancellationToken c) => p.Publish(new Other(), c); } public sealed record Other : IDomainEvent;",
        Valid + Pay("ICommand") + Once + Host("m.AddModule<AppModule>().AddBehavior(typeof(Once<,>));"),
        Valid + Pay("ICommand"),
        Generic + "internal sealed class All<T> : INotificationHandler<Made<T>> where T : IEntity" + HandleMade + "internal sealed class A<T> : IRequestHandler<Get<T>, int> where T : IEntity" + HandleGet
            + "internal sealed class Own : IRequestHandler<Get<Order>, int> { public ValueTask<int> Handle(Get<Order> q, CancellationToken c) => default; }"
            + Host("m.AddModule<AppModule>();") + Caller("s.Send(new Get<Order>(), c)") + "public class Any<T> { public ValueTask<int> Go(ISender s) => s.Send(new Get<T>()); }",
        Generic.Replace("]", ", ModuleHandler(typeof(All<string>)), ModuleHandler(typeof(Two<int, Order[]>))]", StringComparison.Ordinal) + "internal sealed class All<T> : INotificationHandler<Made<T>>" + HandleMade
            + "internal sealed class Two<A, B> : INotificationHandler<Made<A>>" + HandleMade.Replace("<T>", "<A>", StringComparison.Ordinal),
        Module + "public interface IShopEvent : INotification; public sealed record Opened : IShopEvent; internal sealed class All<T> : INotificationHandler<T> where T : IShopEvent { public ValueTask Handle(T n, CancellationToken c) => default; }",
        "public class Unrelated { public void AddBehavior(int x) { } void M(Unrelated u) => u.AddBehavior(1); }",
    ];

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task Wrong_use_is_reported_once(string id, string source) => Assert.Equal([id], (await Compiler.Analyze(source)).Select(static d => d.Id));

    [Theory]
    [MemberData(nameof(Right))]
    public async Task Correct_use_is_not_reported(string source) => Assert.Empty(await Compiler.Analyze(source));

    [Fact]
    public void A_cache_scope_must_be_chosen()
        => Assert.Contains(Compiler.Create("Test", [], ["[Cached] public sealed record Get : IQuery<int>;"]).GetDiagnostics(TestContext.Current.CancellationToken), static d => d is { Id: "CS7036", Severity: DiagnosticSeverity.Error });

    [Fact]
    public async Task A_missing_permission_is_reported_only_when_asked_for()
    {
        const string Commands = "public sealed record Open : ICommand<int>; [AllowEveryone] public sealed record Known : ICommand<int>; [RequirePermission(\"x\")] public sealed record Closed : ICommand<int>; public sealed record Get : IQuery<int>;";
        var application = Compiler.Create("Test", [], [Commands]);
        Assert.Empty(await Compiler.Analyze(application));
        var strict = application.WithOptions(application.Options.WithSpecificDiagnosticOptions([new("VMED030", ReportDiagnostic.Error)]));
        Assert.Contains("'Open'", Assert.Single(await Compiler.Analyze(strict)).GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[AITool(\"x\"), RequirePermission(\"p\")] public sealed record Get : IQuery<int>;", null)]
    [InlineData("[AITool(\"x\"), AllowEveryone] public sealed record Get : IQuery<int>;", null)]
    [InlineData("[RequirePermission(\"p\")] public abstract record Closed; [AITool(\"x\")] public sealed record Get : Closed, IQuery<int>;", null)]
    [InlineData("[AITool(\"x\")] public sealed record Get : IQuery<int>;", "VMED042")]
    [InlineData("[AllowEveryone] public abstract record Open; [AITool(\"x\")] public sealed record Get : Open, IQuery<int>;", "VMED042")]
    [InlineData("[AITool(\"x\"), AllowEveryone] public sealed record Do : ICommand<int>;", "VMED041")]
    [InlineData("[AITool(\"x\"), AllowEveryone] public sealed record Do : IRequest<int>;", "VMED041")]
    [InlineData("[AITool(\"x\"), AllowEveryone] public sealed record Watch : IStreamQuery<int>;", "VMED041")]
    public async Task Only_a_query_with_a_rule_for_its_callers_can_be_a_tool(string message, string? expected)
        => Assert.Equal(expected is null ? [] : [expected], (await Compiler.Analyze(message)).Select(static d => d.Id));

    [Fact]
    public async Task The_application_checks_the_tools_of_a_project_without_the_analyzer()
    {
        var contracts = Compiler.Project("Contracts", true, [], "[AITool(\"x\")] public sealed record Get : IQuery<int>;");
        var application = Compiler.Create("App", [contracts], [
            """
            [MediatorModule] public sealed partial class AppModule;
            internal sealed class Handler : IRequestHandler<Get, int> { public ValueTask<int> Handle(Get r, CancellationToken c) => new(1); }
            static class P { static void Main() => new ServiceCollection().AddMediator(m => m.AddModule<AppModule>()); }
            """], OutputKind.ConsoleApplication);
        Assert.Equal(["VMED042"], (await Compiler.Analyze(application)).Select(static d => d.Id));
    }

    [Fact]
    public async Task A_circle_of_sends_is_reported_once()
    {
        var result = await Compiler.Analyze(Module + Sender("First", "Second", "s.Send(new Second(), c)") + Sender("Second", "First", "s.Send(new First(), c)"));
        Assert.Equal(["VMED015", "VMED015", "VMED016"], result.Select(static d => d.Id).Order());
        Assert.Contains("First -> Second -> First", result.Single(static d => d.Id == "VMED016").GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_notification_that_publishes_itself_again_is_a_circle()
        => Assert.Equal(["VMED016"], (await Compiler.Analyze(Module + Event
            + "internal sealed class Listener(IPublisher p) : INotificationHandler<Placed> { public ValueTask Handle(Placed n, CancellationToken c) => p.Publish(new Placed(), c); }")).Select(static d => d.Id));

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
