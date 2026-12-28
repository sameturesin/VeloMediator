using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using VeloMediator.Generator.Tests;

namespace VeloMediator.Migration.Tests;

/// <summary>Every example is compiled twice: before against MediatR 12.5.0, and afterwards against VeloMediator with its generator and its analyzer.</summary>
public sealed class MigrationTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"MediatR\" Version=\"12.5.0\" />\n  </ItemGroup>\n</Project>\n";
    private const string Usings = "using System;\nusing System.Collections.Generic;\nusing System.Reflection;\nusing System.Threading;\nusing System.Threading.Tasks;\nusing Microsoft.Extensions.DependencyInjection;\nusing MediatR;\n\nnamespace Shop.App;\n\n";
    private const string Get = "public sealed record Get(int Id) : IRequest<string>;\n";
    private const string Do = "public sealed record Do : IRequest;\n";

    private static readonly MetadataReference[] s_mediatR = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(static p => Path.GetFileNameWithoutExtension(p) is "MediatR" or "MediatR.Contracts").Select(static p => MetadataReference.CreateFromFile(p))];

    [Theory]
    [InlineData("async Task<string> Handle(Get q, CancellationToken c) { await Task.Yield(); return \"a\"; }", "async ValueTask<string> Handle(Get q, CancellationToken c) { await Task.Yield(); return \"a\"; }")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) => Task.FromResult(\"a\");", "ValueTask<string> Handle(Get q, CancellationToken c) => ValueTask.FromResult(\"a\");")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) => Load(q);", "ValueTask<string> Handle(Get q, CancellationToken c) => new ValueTask<string>(Load(q));")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) => q.Id == 0 ? Task.FromResult(\"a\") : (Load(q));", "ValueTask<string> Handle(Get q, CancellationToken c) => q.Id == 0 ? ValueTask.FromResult(\"a\") : (new ValueTask<string>(Load(q)));")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) => q.Id switch { 0 => Task.FromException<string>(new Exception()), 1 => throw new Exception(), _ => Load(q) };", "ValueTask<string> Handle(Get q, CancellationToken c) => q.Id switch { 0 => ValueTask.FromException<string>(new Exception()), 1 => throw new Exception(), _ => new ValueTask<string>(Load(q)) };")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) { Func<int> f = () => { return 1; }; return Load(q); }", "ValueTask<string> Handle(Get q, CancellationToken c) { Func<int> f = () => { return 1; }; return new ValueTask<string>(Load(q)); }")]
    [InlineData("Task<string> Handle(Get q, CancellationToken c) => throw new Exception();", "ValueTask<string> Handle(Get q, CancellationToken c) => throw new Exception();")]
    public Task Handlers_with_a_response(string before, string after)
        => Check(Get + "public sealed class H : IRequestHandler<Get, string>\n{\n    public " + before + "\n    private Task<string> Load(Get q) => Task.FromResult(\"b\");\n}",
            Get + "public sealed class H : IRequestHandler<Get, string>\n{\n    public " + after + "\n    private Task<string> Load(Get q) => Task.FromResult(\"b\");\n}");

    [Theory]
    [InlineData("async Task Handle(Do q, CancellationToken c)\n    {\n        await Work();\n    }", "async ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        await Work();\n        return Unit.Value;\n    }")]
    [InlineData("async Task Handle(Do q, CancellationToken c) { if (c.CanBeCanceled) return; await Work(); }", "async ValueTask<Unit> Handle(Do q, CancellationToken c) { if (c.CanBeCanceled) return Unit.Value; await Work(); return Unit.Value; }")]
    [InlineData("async Task Handle(Do q, CancellationToken c) => await Work();", "async ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        await Work();\n        return Unit.Value;\n    }")]
    [InlineData("Task Handle(Do q, CancellationToken c) => Work();", "async ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        await Work();\n        return Unit.Value;\n    }")]
    [InlineData("Task Handle(Do q, CancellationToken c)\n    {\n        if (c.CanBeCanceled) return Task.CompletedTask;\n        return Work();\n    }", "async ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        if (c.CanBeCanceled) { await Task.CompletedTask; return Unit.Value; }\n        await Work();\n        return Unit.Value;\n    }")]
    [InlineData("Task Handle(Do q, CancellationToken c)\n    {\n        return Task.CompletedTask;\n    }", "ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        return ValueTask.FromResult(Unit.Value);\n    }")]
    [InlineData("async Task Handle(Do q, CancellationToken c)\n    {\n        await Work();\n        throw new Exception();\n    }", "async ValueTask<Unit> Handle(Do q, CancellationToken c)\n    {\n        await Work();\n        throw new Exception();\n    }")]
    [InlineData("Task Handle(Do q, CancellationToken c) => Task.FromException(new Exception());", "ValueTask<Unit> Handle(Do q, CancellationToken c) => ValueTask.FromException<Unit>(new Exception());")]
    public Task Handlers_without_a_response(string before, string after)
        => Check(Do + "public sealed class H : IRequestHandler<Do>\n{\n    public " + before + "\n    private Task Work() => Task.CompletedTask;\n}",
            "public sealed record Do : IRequest<Unit>;\npublic sealed class H : IRequestHandler<Do, Unit>\n{\n    public " + after + "\n    private Task Work() => Task.CompletedTask;\n}");

    [Theory]
    [InlineData("Task Handle(E e, CancellationToken c) => Task.CompletedTask;", "ValueTask Handle(E e, CancellationToken c) => ValueTask.CompletedTask;")]
    [InlineData("Task Handle(E e, CancellationToken c) => Task.Delay(1, c);", "ValueTask Handle(E e, CancellationToken c) => new ValueTask(Task.Delay(1, c));")]
    [InlineData("async Task Handle(E e, CancellationToken c) { await Task.Yield(); }", "async ValueTask Handle(E e, CancellationToken c) { await Task.Yield(); }")]
    public Task Notification_handlers(string before, string after)
        => Check("public sealed record E : INotification;\npublic sealed class H : INotificationHandler<E> { public " + before + " }", "public sealed record E : INotification;\npublic sealed class H : INotificationHandler<E> { public " + after + " }");

    [Fact]
    public Task One_class_for_several_messages() => Check(
        Get + Do + "public sealed class H : IRequestHandler<Get, string>, IRequestHandler<Do>\n{\n    public Task<string> Handle(Get q, CancellationToken c) => Task.FromResult(\"\");\n    Task IRequestHandler<Do>.Handle(Do q, CancellationToken c) => Task.CompletedTask;\n}",
        Get + "public sealed record Do : IRequest<Unit>;\npublic sealed class H : IRequestHandler<Get, string>, IRequestHandler<Do, Unit>\n{\n    public ValueTask<string> Handle(Get q, CancellationToken c) => ValueTask.FromResult(\"\");\n    ValueTask<Unit> IRequestHandler<Do, Unit>.Handle(Do q, CancellationToken c) => ValueTask.FromResult(Unit.Value);\n}");

    [Fact]
    public Task Interfaces_and_base_classes_of_the_solution_are_followed() => Check(
        "public interface ICmd<T> : IRequest<T>;\npublic interface ICmdHandler<C, T> : IRequestHandler<C, T> where C : ICmd<T>;\npublic sealed record Do : ICmd<string>;\npublic abstract class Base<C> : ICmdHandler<C, string> where C : ICmd<string>\n{\n    public abstract Task<string> Handle(C q, CancellationToken c);\n}\npublic sealed class H : Base<Do>\n{\n    public override async Task<string> Handle(Do q, CancellationToken c) { await Task.Yield(); return \"\"; }\n}",
        "public interface ICmd<T> : IRequest<T>;\npublic interface ICmdHandler<C, T> : IRequestHandler<C, T> where C : ICmd<T>;\npublic sealed record Do : ICmd<string>;\npublic abstract class Base<C> : ICmdHandler<C, string> where C : ICmd<string>\n{\n    public abstract ValueTask<string> Handle(C q, CancellationToken c);\n}\npublic sealed class H : Base<Do>\n{\n    public override async ValueTask<string> Handle(Do q, CancellationToken c) { await Task.Yield(); return \"\"; }\n}");

    [Theory]
    [InlineData("where Q : notnull", "where Q : IRequest<R>")]
    [InlineData("where Q : IRequest<R>", "where Q : IRequest<R>")]
    [InlineData("where Q : class, IBaseRequest", "where Q : class, IRequest<R>")]
    [InlineData("where R : class", "where Q : IRequest<R>\n    where R : class")]
    [InlineData("where Q : class, new()", "where Q : class, IRequest<R>, new()")]
    [InlineData("where Q : IMarker", "where Q : IMarker, IRequest<R>")]
    [InlineData("where Q : ICmd<R>", "where Q : ICmd<R>")]
    public Task Behavior_constraints(string before, string after)
    {
        const string Types = "public interface IMarker;\npublic interface ICmd<T> : IRequest<T>;\n";
        return Check(
            Types + $"public sealed class B<Q, R> : IPipelineBehavior<Q, R> {before}\n{{\n    public async Task<R> Handle(Q request, RequestHandlerDelegate<R> next, CancellationToken token)\n    {{\n        return await next();\n    }}\n}}",
            Types + $"public sealed class B<Q, R> : IPipelineBehavior<Q, R> {after}\n{{\n    public async ValueTask<R> Handle(Q request, RequestPipeline<Q, R> next, CancellationToken token)\n    {{\n        return await next.Invoke(request, token);\n    }}\n}}");
    }

    [Theory]
    [InlineData("next()", "next.Invoke(q, c)")]
    [InlineData("next.Invoke()", "next.Invoke(q, c)")]
    [InlineData("next(CancellationToken.None)", "next.Invoke(q, CancellationToken.None)")]
    [InlineData("Again(() => next())", "new ValueTask<R>(Again(() => next.Invoke(q, c).AsTask()))")]
    public Task The_next_step(string before, string after) => Check(
        $"public sealed class B<Q, R> : IPipelineBehavior<Q, R>\n    where R : class\n    where Q : IRequest<R>\n{{\n    public Task<R> Handle(Q q, RequestHandlerDelegate<R> next, CancellationToken c) => {before};\n    private static Task<R> Again(Func<Task<R>> f) => f();\n}}",
        $"public sealed class B<Q, R> : IPipelineBehavior<Q, R>\n    where R : class\n    where Q : IRequest<R>\n{{\n    public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => {after};\n    private static Task<R> Again(Func<Task<R>> f) => f();\n}}");

    [Fact]
    public Task Pre_and_post_processors_become_behaviors() => Check(
        Get + "public sealed class Pre<Q> : MediatR.Pipeline.IRequestPreProcessor<Q>\n    where Q : notnull\n{\n    public Task Process(Q q, CancellationToken c) => Task.CompletedTask;\n}\n"
            + "public sealed class Post : MediatR.Pipeline.IRequestPostProcessor<Get, string>\n{\n    public Task Process(Get q, string answer, CancellationToken c) => Task.CompletedTask;\n}\n"
            + "public static class S\n{\n    public static object Test() => new Pre<Get>();\n    public static void Add(IServiceCollection s) => s.AddMediatR(c => c.AddRequestPostProcessor<Post>().AddOpenRequestPreProcessor(typeof(Pre<>)));\n}",
        Get + "public sealed class Pre<Q, TResponse> : IPipelineBehavior<Q, TResponse>\n    where Q : IRequest<TResponse>\n{\n    public Task Process(Q q, CancellationToken c) => Task.CompletedTask;\n\n    public async ValueTask<TResponse> Handle(Q q, RequestPipeline<Q, TResponse> next, CancellationToken c)\n    {\n        await Process(q, c);\n        return await next.Invoke(q, c);\n    }\n}\n"
            + "public sealed class Post : IPipelineBehavior<Get, string>\n{\n    public Task Process(Get q, string answer, CancellationToken c) => Task.CompletedTask;\n\n    public async ValueTask<string> Handle(Get q, RequestPipeline<Get, string> next, CancellationToken c)\n    {\n        var answer = await next.Invoke(q, c);\n        await Process(q, answer, c);\n        return answer;\n    }\n}\n"
            + "public static class S\n{\n    public static object Test() => new Pre<Get, string>();\n    public static void Add(IServiceCollection s) => s.AddMediator(m => m\n        .AddBehavior(typeof(Pre<,>))\n        .AddBehavior(typeof(Post)));\n}");

    [Fact]
    public Task A_request_of_any_type_is_an_object() => Check(
        Get + "public sealed class C(ISender sender)\n{\n    public Task<T> One<T>(IRequest<T> q) => sender.Send(q);\n    public async Task One(IBaseRequest q) => await sender.Send(q);\n    public async Task All(System.Collections.Generic.List<MediatR.IBaseRequest> all) { foreach (var q in all) await sender.Send(q); }\n    public static void Log<Q>(Q q) where Q : IBaseRequest { }\n}",
        Get + "public sealed class C(ISender sender)\n{\n    public Task<T> One<T>(IRequest<T> q) => sender.Send(q).AsTask();\n    public async Task One(object q) => await sender.Send(q);\n    public async Task All(System.Collections.Generic.List<object> all) { foreach (var q in all) await sender.Send(q); }\n    public static void Log<Q>(Q q) where Q : notnull { }\n}");

    [Fact]
    public Task A_mediator_in_a_property_or_field_is_found() => Check(
        Get + "public abstract class Base\n{\n    protected ISender Sender { get; set; } = null!;\n    protected readonly IMediator? _mediator;\n}\npublic sealed class C : Base\n{\n    public Task<string> A() => this.Sender.Send(new Get(1));\n    public Task<string> B() => _mediator!.Send(new Get(1));\n    public Task<string>? D() => _mediator?.Send(new Get(1));\n    public Task<string> E(IServiceProvider p) => p.GetRequiredService<ISender>().Send(new Get(1));\n    public async Task F() => await (_mediator!).Send(new Get(1));\n    public void G(System.Collections.Generic.Queue<int> bus) => bus.Enqueue(1);\n}",
        Get + "public abstract class Base\n{\n    protected ISender Sender { get; set; } = null!;\n    protected readonly IMediator? _mediator;\n}\npublic sealed class C : Base\n{\n    public Task<string> A() => this.Sender.Send(new Get(1)).AsTask();\n    public Task<string> B() => _mediator!.Send(new Get(1)).AsTask();\n    public Task<string>? D() => _mediator?.Send(new Get(1)).AsTask();\n    public Task<string> E(IServiceProvider p) => p.GetRequiredService<ISender>().Send(new Get(1)).AsTask();\n    public async Task F() => await (_mediator!).Send(new Get(1));\n    public void G(System.Collections.Generic.Queue<int> bus) => bus.Enqueue(1);\n}");

    [Fact]
    public Task Unit_is_followed_wherever_it_is_written() => Check(
        "public sealed record Do(Unit? Unit = null) : IRequest<Unit>;\npublic sealed class H : IRequestHandler<Do, Unit>\n{\n    public Task<Unit> Handle(Do q, CancellationToken c) => q.Unit is null ? MediatR.Unit.Task : Other();\n    private static Task<Unit> Other() => Unit.Task;\n    public static Unit Value => MediatR.Unit.Value;\n}",
        "public sealed record Do(Unit? Unit = null) : IRequest<Unit>;\npublic sealed class H : IRequestHandler<Do, Unit>\n{\n    public ValueTask<Unit> Handle(Do q, CancellationToken c) => q.Unit is null ? ValueTask.FromResult(Unit.Value) : new ValueTask<Unit>(Other());\n    private static Task<Unit> Other() => Task.FromResult(Unit.Value);\n    public static Unit Value => VeloMediator.Unit.Value;\n}");

    [Fact]
    public void What_the_tool_cannot_know_is_reported()
    {
        var result = Migrator.Run(new Dictionary<string, string>
        {
            ["App/App.csproj"] = Project,
            ["App/A.cs"] = "using MediatR;\nusing MediatR.Pipeline;\n"
                + "record R : IBaseRequest;\n"
                + "class B<Q, S> : IPipelineBehavior<Q, S> where Q : notnull { public Task<S> Handle(Q q, RequestHandlerDelegate<S> next, CancellationToken c) => Run(next); }\n"
                + "class P<Q> : IRequestPreProcessor<Q> { public Task Process(Q q, CancellationToken c) => Task.CompletedTask; }\n"
                + "class T { object Get<Q>() => new P<Q>(); }\n"
                + "static class S { static void Add(IServiceCollection s) => s.AddTransient(typeof(IPipelineBehavior<,>), typeof(B<,>)).AddLogging();\nstatic void Try(IServiceCollection s) => s.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(B<,>)));\nstatic void More(IServiceCollection s) { s.AddTransient(typeof(IPipelineBehavior<,>), typeof(B<,>)); } }\n",
        });
        Assert.Collection(
            result.Notes.Select(static n => $"{n.Line}: {n.Text}"),
            static n => Assert.StartsWith("3: IBaseRequest has no counterpart", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("4: 'next' is a value of type RequestPipeline now", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("6: 'P' has a second type parameter now", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("7: VeloMediator does not look for behaviors in the container, so", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("8: VeloMediator does not look for behaviors in the container, so", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("9: VeloMediator does not look for behaviors in the container. Move", n, StringComparison.Ordinal));
    }

    [Fact]
    public Task Streams() => Check(
        "public sealed record All : IStreamRequest<int>;\npublic sealed class H : IStreamRequestHandler<All, int>\n{\n    public async IAsyncEnumerable<int> Handle(All q, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken c) { await Task.Yield(); yield return 1; }\n}\npublic sealed class B<Q, T> : IStreamPipelineBehavior<Q, T> where Q : notnull\n{\n    public IAsyncEnumerable<T> Handle(Q q, StreamHandlerDelegate<T> next, CancellationToken c) => next();\n}\npublic class C(ISender sender) { public IAsyncEnumerable<int> Get(CancellationToken c) => sender.CreateStream(new All(), c); }",
        "public sealed record All : IStreamQuery<int>;\npublic sealed class H : IStreamQueryHandler<All, int>\n{\n    public async IAsyncEnumerable<int> Handle(All q, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken c) { await Task.Yield(); yield return 1; }\n}\npublic sealed class B<Q, T> : IStreamBehavior<Q, T> where Q : IStreamQuery<T>\n{\n    public IAsyncEnumerable<T> Handle(Q q, StreamPipeline<Q, T> next, CancellationToken c) => next.Invoke(q, c);\n}\npublic class C(ISender sender) { public IAsyncEnumerable<int> Get(CancellationToken c) => sender.Stream(new All(), c); }");

    [Theory]
    [InlineData("async Task<string> M(ISender s) => await s.Send(new Get(1));", null)]
    [InlineData("async Task<string> M(ISender s) => await s.Send(new Get(1)).ConfigureAwait(false);", null)]
    [InlineData("Task<string> M(ISender s) => s.Send(new Get(1));", "Task<string> M(ISender s) => s.Send(new Get(1)).AsTask();")]
    [InlineData("Task M(IPublisher s) { return s.Publish(new object()); }", "Task M(IPublisher s) { return s.Publish(new object()).AsTask(); }")]
    [InlineData("string M(IMediator s) => s.Send(new Get(1)).Result;", "string M(IMediator s) => s.Send(new Get(1)).AsTask().Result;")]
    [InlineData("Task M(IServiceProvider p) { var s = p.GetRequiredService<ISender>(); return Task.WhenAll(s.Send(new Get(1)), s.Send(new Get(2))); }", "Task M(IServiceProvider p) { var s = p.GetRequiredService<ISender>(); return Task.WhenAll(s.Send(new Get(1)).AsTask(), s.Send(new Get(2)).AsTask()); }")]
    [InlineData("Task M(Bus s) => s.Send(1);", null)]
    public Task Callers(string before, string? after)
    {
        const string Rest = "public class Bus { public Task Send(int x) => Task.CompletedTask; }\npublic sealed class H : IRequestHandler<Get, string> { public ";
        return Check(
            Get + Rest + "Task<string> Handle(Get q, CancellationToken c) => Task.FromResult(\"\"); }\npublic class C { public " + before + " }",
            Get + Rest + "ValueTask<string> Handle(Get q, CancellationToken c) => ValueTask.FromResult(\"\"); }\npublic class C { public " + (after ?? before) + " }");
    }

    [Theory]
    [InlineData("s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(Get).Assembly));", "s.AddMediator(m => m.AddModule<AppModule>());")]
    [InlineData("s.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<Get>());", "s.AddMediator(m => m.AddModule<AppModule>());")]
    [InlineData("s.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies([Assembly.GetExecutingAssembly()]));", "s.AddMediator(m => m.AddModule<AppModule>());")]
    [InlineData("var a = typeof(Get).Assembly; s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(a));", "var a = typeof(Get).Assembly; s.AddMediator(m => m.AddModule<AppModule>());")]
    [InlineData("s.AddMediatR(cfg =>\n        {\n            cfg.RegisterServicesFromAssembly(typeof(Get).Assembly);\n            cfg.Lifetime = ServiceLifetime.Scoped;\n            cfg.AddOpenBehavior(typeof(B<,>)).AddOpenBehavior(typeof(B2<,>), ServiceLifetime.Scoped);\n        });",
        "s.AddMediator(m => m\n            .AddModule<AppModule>()\n            .AddBehavior(typeof(B<,>))\n            .AddBehavior(typeof(B2<,>), ServiceLifetime.Scoped));")]
    [InlineData("s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(Get).Assembly));\n        s.AddTransient(typeof(IPipelineBehavior<,>), typeof(B<,>));\n        s.AddScoped(typeof(IPipelineBehavior<,>), typeof(B2<,>));",
        "s.AddMediator(m => m\n            .AddModule<AppModule>()\n            .AddBehavior(typeof(B<,>))\n            .AddBehavior(typeof(B2<,>), ServiceLifetime.Scoped));")]
    [InlineData("s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(Get).Assembly).AddBehavior<IPipelineBehavior<Get, string>, One>());",
        "s.AddMediator(m => m\n            .AddModule<AppModule>()\n            .AddBehavior(typeof(One)));")]
    public Task Registration(string before, string after)
    {
        string Behavior(string head, string q, string r, bool isOld) => $"public sealed class {head} {{ public async {(isOld ? "Task" : "ValueTask")}<{r}> Handle({q} q, {(isOld ? $"RequestHandlerDelegate<{r}>" : $"RequestPipeline<{q}, {r}>")} next, CancellationToken c) => await {(isOld ? "next()" : "next.Invoke(q, c)")}; }}\n";
        string Source(string setup, bool isOld)
        {
            var task = isOld ? "Task" : "ValueTask";
            return Get + $"public sealed class H : IRequestHandler<Get, string> {{ public {task}<string> Handle(Get q, CancellationToken c) => {task}.FromResult(\"\"); }}\n"
                + Behavior("B<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R>", "Q", "R", isOld) + Behavior("B2<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R>", "Q", "R", isOld) + Behavior("One : IPipelineBehavior<Get, string>", "Get", "string", isOld)
                + "public static class Setup\n{\n    public static void Add(IServiceCollection s)\n    {\n        " + setup + "\n    }\n}";
        }

        return Check(Source(before, true), Source(after, false));
    }

    [Fact]
    public void What_has_no_counterpart_is_reported()
    {
        var result = Migrator.Run(new Dictionary<string, string>
        {
            ["App/App.csproj"] = Project.Replace("net10.0", "net8.0", StringComparison.Ordinal),
            ["App/A.cs"] = Usings.Replace("using MediatR;", "using MediatR;\nusing MediatR.Pipeline;", StringComparison.Ordinal)
                + "public class P : IRequestPreProcessor<Get> { }\npublic class M : IMediator { }\nstatic class S { static void A(IServiceCollection s, Assembly x) => s.AddMediatR(c => { c.RegisterServicesFromAssembly(x); c.AddRequestPreProcessor<P>(); c.NotificationPublisher = new TaskWhenAllPublisher(); }); }",
        });
        Assert.Collection(
            result.Notes.Where(static n => n.Path == "App/A.cs").Select(static n => $"{n.Line}: {n.Text}"),
            static n => Assert.StartsWith("12: This pre-processor could not be changed", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("13: 'M' implements IMediator itself", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("14: It is not clear which project 'x' means", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("14: 'c.AddRequestPreProcessor<P>()' has no counterpart", n, StringComparison.Ordinal),
            static n => Assert.StartsWith("14: Each notification chooses its strategy", n, StringComparison.Ordinal));
        Assert.Contains("'net8.0'", Assert.Single(result.Notes, static n => n is { Path: "App/App.csproj", Line: 3 }).Text, StringComparison.Ordinal);
        Assert.Contains("// TODO VeloMediator: c.AddRequestPreProcessor<P>()", result.Changed["App/A.cs"], StringComparison.Ordinal);
        Assert.DoesNotContain("MediatR", result.Changed["App/A.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_type_with_the_same_name_as_one_of_VeloMediator_stays_the_own_one()
    {
        const string Own = "using MediatR;\nnamespace Shop.Messaging;\npublic interface ICommand<T> : IRequest<T>;\npublic interface IDomainEvent : INotification;\n";
        const string Handler = "using System.Threading;\nusing System.Threading.Tasks;\nusing MediatR;\nusing Shop.Messaging;\nnamespace Shop.App;\npublic sealed record Do : ICommand<int>;\npublic sealed record Done : IDomainEvent;\npublic sealed class H(IPublisher p) : IRequestHandler<Do, int>\n{\n    public async Task<int> Handle(Do q, CancellationToken c) { await p.Publish(new Done(), c); return 1; }\n}\n";
        var after = await Compile(new() { ["A.csproj"] = Project, ["Own.cs"] = Own, ["Handler.cs"] = Handler }, isLibrary: true);
        Assert.DoesNotContain("using VeloMediator;", after.Changed["Handler.cs"], StringComparison.Ordinal);
        Assert.Contains("H(VeloMediator.IPublisher p) : VeloMediator.IRequestHandler<Do, int>", after.Changed["Handler.cs"], StringComparison.Ordinal);
        Assert.Contains("using VeloMediator;", after.Changed["Own.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_global_using_is_removed_only_when_it_would_be_ambiguous()
    {
        const string Global = "global using MediatR;\n";
        const string Plain = "namespace Shop.App;\npublic sealed record E : INotification;\n";
        var simple = await Compile(new() { ["A.csproj"] = Project, ["Global.cs"] = Global, ["E.cs"] = Plain }, isLibrary: true);
        Assert.Equal("global using VeloMediator;\n", simple.Changed["Global.cs"]);
        Assert.False(simple.Changed.ContainsKey("E.cs"));

        var conflict = await Compile(new() { ["A.csproj"] = Project, ["Global.cs"] = Global, ["E.cs"] = Plain, ["Own.cs"] = "namespace Shop.Own;\npublic interface ICommand<T> : IRequest<T>;\n", ["Do.cs"] = "using Shop.Own;\nnamespace Shop.App;\npublic sealed record Do : ICommand<int>;\n" }, isLibrary: true);
        Assert.Equal("", conflict.Changed["Global.cs"]);
        Assert.StartsWith("using VeloMediator;", conflict.Changed["E.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public void Commands_and_queries_by_name()
    {
        var files = new Dictionary<string, string> { ["A.csproj"] = Project, ["A.cs"] = Usings + "public record PlaceCommand : IRequest<int>;\npublic record DropCommand : IRequest;\npublic record GetQuery : IRequest<int>;\npublic record Other : IRequest<int>;" };
        Assert.EndsWith("public record PlaceCommand : ICommand<int>;\npublic record DropCommand : ICommand<Unit>;\npublic record GetQuery : IQuery<int>;\npublic record Other : IRequest<int>;", Migrator.Run(files, commandsAndQueries: true).Changed["A.cs"], StringComparison.Ordinal);
        Assert.Contains("PlaceCommand : IRequest<int>", Migrator.Run(files).Changed["A.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public void Several_projects_and_their_files()
    {
        const string Handler = Get + "public sealed class H : IRequestHandler<Get, string> { public Task<string> Handle(Get q, CancellationToken c) => Task.FromResult(\"\"); }";
        const string Plain = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <ItemGroup>\r\n    <ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />\r\n  </ItemGroup>\r\n</Project>\r\n";
        var result = Migrator.Run(new Dictionary<string, string>
        {
            ["Directory.Packages.props"] = "<Project>\n  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>\n  <ItemGroup>\n    <PackageVersion Include=\"MediatR\" Version=\"12.4.1\" />\n    <PackageVersion Include=\"MediatR.Contracts\" Version=\"2.0.1\" />\n    <PackageVersion Include=\"Other\" Version=\"1.0.0\" />\n  </ItemGroup>\n</Project>\n",
            ["Shop.Core/Shop.Core.csproj"] = "<Project>\n    <PackageReference Include=\"MediatR.Contracts\" />\n</Project>\n",
            ["Shop.Core/E.cs"] = "namespace Shop.Core;\npublic record E : MediatR.INotification;\n",
            ["Shop.Orders/Shop.Orders.csproj"] = Plain,
            ["Shop.Orders/H.cs"] = (Usings.Replace("Shop.App", "Shop.Orders.Handlers", StringComparison.Ordinal) + Handler).Replace("\n", "\r\n", StringComparison.Ordinal),
            ["Shop.Api/Shop.Api.csproj"] = "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"MediatR\" />\n    <ProjectReference Include=\"../Shop.Orders/Shop.Orders.csproj\" />\n  </ItemGroup>\n</Project>\n",
            ["Shop.Api/Program.cs"] = "using Shop.Orders.Handlers;\n\nbuilder.Services.AddMediatR(c => c.RegisterServicesFromAssembly(typeof(H).Assembly));\n",
        });
        Assert.Equal(["Shop.Orders/OrdersModule.cs"], result.Added);
        Assert.Contains("namespace Shop.Orders;\r\n", result.Changed["Shop.Orders/OrdersModule.cs"], StringComparison.Ordinal);
        Assert.Equal("using Shop.Orders.Handlers;\nusing VeloMediator;\n\nbuilder.Services.AddMediator(m => m.AddModule<Shop.Orders.OrdersModule>());\n", result.Changed["Shop.Api/Program.cs"]);
        Assert.Equal("namespace Shop.Core;\npublic record E : VeloMediator.INotification;\n", result.Changed["Shop.Core/E.cs"]);
        Assert.Contains("\"VeloMediator.Abstractions\" />", result.Changed["Shop.Core/Shop.Core.csproj"], StringComparison.Ordinal);
        Assert.Contains("\r\n    <PackageReference Include=\"VeloMediator\" />\r\n", result.Changed["Shop.Orders/Shop.Orders.csproj"], StringComparison.Ordinal);
        var versions = result.Changed["Directory.Packages.props"];
        Assert.Contains($"\"VeloMediator\" Version=\"{Migrator.Version}\"", versions, StringComparison.Ordinal);
        Assert.Contains($"\"VeloMediator.Abstractions\" Version=\"{Migrator.Version}\"", versions, StringComparison.Ordinal);
        Assert.Contains("\"Other\" Version=\"1.0.0\"", versions, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void A_solution_without_MediatR_and_a_migrated_one_stay_as_they_are()
    {
        var files = new Dictionary<string, string> { ["A.csproj"] = Project, ["A.cs"] = Usings + Get + "public sealed class H : IRequestHandler<Get, string> { public Task<string> Handle(Get q, CancellationToken c) => Task.FromResult(\"\"); }\nstatic class S { static void A(IServiceCollection s) => s.AddMediatR(c => c.RegisterServicesFromAssembly(typeof(Get).Assembly)); }" };
        var first = Migrator.Run(files);
        Assert.Equal(3, first.Changed.Count);
        Assert.Empty(Migrator.Run(first.Changed).Changed);
    }

    private static async Task Check(string before, string after)
    {
        var result = await Compile(new() { ["App/Shop.App.csproj"] = Project, ["App/Code.cs"] = Usings + before }, isLibrary: true);
        Assert.Equal(Usings.Replace("using MediatR;", "using VeloMediator;", StringComparison.Ordinal) + after, result.Changed["App/Code.cs"]);
        Assert.Empty(result.Notes);
    }

    private static async Task<MigrationResult> Compile(Dictionary<string, string> files, bool isLibrary)
    {
        Assert.True(isLibrary);
        AssertCompiles(Create(files, s_mediatR));
        var result = Migrator.Run(files);
        foreach (var (path, text) in result.Changed)
        {
            files[path] = text;
        }

        // Without the references, the names of MediatR would be errors.
        var compilation = Create(files, []);
        Compiler.Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        AssertCompiles(output);
        Assert.Empty((await Compiler.Analyze(compilation)).Where(static d => d.Id is not ("VMED001" or "VMED012" or "VMED015" or "VMED022")));
        return result;
    }

    private static CSharpCompilation Create(Dictionary<string, string> files, MetadataReference[] references)
    {
        var compilation = Compiler.Create("Test", references, []);
        if (references.Length > 0)
        {
            compilation = compilation.RemoveReferences(compilation.References.Where(static r => Path.GetFileName(r.Display) is "VeloMediator.dll" or "VeloMediator.Abstractions.dll"));
        }

        return compilation.AddSyntaxTrees(files.Where(static f => f.Key.EndsWith(".cs", StringComparison.Ordinal)).Select(static f => CSharpSyntaxTree.ParseText(f.Value, Compiler.Options, f.Key)));
    }

    private static void AssertCompiles(Compilation compilation) => Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(static d => d.Severity == DiagnosticSeverity.Error && !d.IsWarningAsError));
}
