using Microsoft.CodeAnalysis;

namespace VeloMediator.Generator.Tests;

public sealed class GeneratorTests
{
    private const string Application = """
        namespace Shop.@event;
        [MediatorModule] public sealed partial class ShopModule;
        public interface ICommand : ICommand<Unit>;
        public interface IAuditable;
        public sealed record Get(int Id) : IQuery<string?>;
        public sealed record Cancel(int Id) : ICommand, IAuditable;
        [System.Obsolete] public sealed record Old : IRequest<System.Collections.Generic.List<string?>>;
        internal sealed class GetHandler : IRequestHandler<Get, string?> { public ValueTask<string?> Handle(Get q, CancellationToken c) => default; }
        [HandlerLifetime(Lifetime.Singleton)]
        internal sealed class CancelHandler : IRequestHandler<Cancel, Unit> { public ValueTask<Unit> Handle(Cancel q, CancellationToken c) => default; }
        [System.Obsolete]
        internal sealed class OldHandler : IRequestHandler<Old, System.Collections.Generic.List<string?>> { public ValueTask<System.Collections.Generic.List<string?>> Handle(Old q, CancellationToken c) => default; }
        public sealed class Log<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R>
        { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        public sealed class Transaction<Q, R> : IPipelineBehavior<Q, R> where Q : ICommand<R>
        { ValueTask<R> IPipelineBehavior<Q, R>.Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        public sealed class Audit<Q, R> : IPipelineBehavior<Q, R> where Q : class, IRequest<R>, IAuditable where R : struct, System.IEquatable<R>
        { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        """;

    private const string Host = """
        static class Host
        {
            public static void Add(IServiceCollection s) => s.AddMediator(m => m.AddModule<Shop.@event.ShopModule>()
                .AddBehavior(typeof(Shop.@event.Log<,>)).AddBehavior(typeof(Shop.@event.Transaction<,>)).AddBehavior(lifetime: ServiceLifetime.Singleton, behaviorType: typeof(Shop.@event.Audit<,>)));
        }
        """;

    [Fact]
    public void Application_with_behaviors() => Snapshot.Match(Compiler.Generate(Application, Host));

    [Fact]
    public void Notifications_and_streams() => Snapshot.Match(Compiler.Generate("""
        namespace Shop;
        [MediatorModule] public sealed partial class ShopModule;
        public interface IAuditable;
        public sealed record List(int Page) : IStreamQuery<string?>, IAuditable;
        public sealed record Placed(int Id) : INotification;
        [NotificationStrategy(PublishStrategy.Background)] public sealed record Changed<T>(T Item) : INotification, IAuditable;
        internal sealed class ListHandler : IStreamQueryHandler<List, string?>
        { public System.Collections.Generic.IAsyncEnumerable<string?> Handle(List q, CancellationToken c) => throw new System.NotSupportedException(); }
        [HandlerLifetime(Lifetime.Singleton)] internal sealed class First : INotificationHandler<Placed>, INotificationHandler<Changed<int>>
        { public ValueTask Handle(Placed n, CancellationToken c) => default; ValueTask INotificationHandler<Changed<int>>.Handle(Changed<int> n, CancellationToken c) => default; }
        internal sealed class Second : INotificationHandler<Placed> { public ValueTask Handle(Placed n, CancellationToken c) => default; }
        public sealed class Log<Q, R> : IStreamBehavior<Q, R> where Q : IStreamQuery<R>
        { public System.Collections.Generic.IAsyncEnumerable<R> Handle(Q q, StreamPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        public sealed class Audit<Q, R> : IStreamBehavior<Q, R> where Q : IStreamQuery<R>, IAuditable
        { public System.Collections.Generic.IAsyncEnumerable<R> Handle(Q q, StreamPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        public sealed class Note<N> : INotificationBehavior<N> where N : INotification
        { public ValueTask Handle(N n, NotificationPipeline<N> next, CancellationToken c) => next.Invoke(n, c); }
        public sealed class NoteAudited<N> : INotificationBehavior<N> where N : class, INotification, IAuditable
        { ValueTask INotificationBehavior<N>.Handle(N n, NotificationPipeline<N> next, CancellationToken c) => next.Invoke(n, c); }
        static class Host { public static void Add(IServiceCollection s) => s.AddMediator(m => m.AddModule<ShopModule>()
            .AddBehavior(typeof(Log<,>)).AddBehavior(typeof(Audit<,>)).AddBehavior(typeof(Note<>)).AddBehavior(typeof(NoteAudited<>))); }
        """));

    /// <summary>The decision about a behavior repeats its constraints. A wrong copy would not compile.</summary>
    [Theory]
    [InlineData("where Q : class, IRequest<R>, IAuditable, new() where R : unmanaged")]
    [InlineData("where Q : IRequest<R>, IAuditable where R : struct, System.IComparable<R>")]
    [InlineData("where Q : notnull, IRequest<R>, IAuditable where R : notnull")]
    public void Every_kind_of_constraint_is_repeated(string constraints) => Assert.Contains("Audit<", Compiler.Generate($$"""
        namespace Shop;
        [MediatorModule] public sealed partial class ShopModule;
        public interface IAuditable;
        public sealed class Get : IQuery<int>, IAuditable;
        public sealed class Text : IQuery<string>, IAuditable;
        internal sealed class GetHandler : IRequestHandler<Get, int> { public ValueTask<int> Handle(Get q, CancellationToken c) => default; }
        internal sealed class TextHandler : IRequestHandler<Text, string> { public ValueTask<string> Handle(Text q, CancellationToken c) => new(""); }
        public sealed class Audit<Q, R> : IPipelineBehavior<Q, R> {{constraints}}
        { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        static class Host { public static void Add(IServiceCollection s) => s.AddMediator(m => m.AddModule<ShopModule>().AddBehavior(typeof(Audit<,>))); }
        """), StringComparison.Ordinal);

    [Fact]
    public void A_partial_message_documents_its_handlers() => Snapshot.Match(Compiler.Generate("""
        namespace Shop;
        public partial record Get : IQuery<int>;
        public readonly partial record struct Moved : INotification;
        public sealed partial class Do : ICommand<int>;
        public sealed record NotPartial : INotification;
        internal sealed class GetHandler : IRequestHandler<Get, int> { public ValueTask<int> Handle(Get q, CancellationToken c) => default; }
        internal sealed class DoHandler : IRequestHandler<Do, int> { public ValueTask<int> Handle(Do q, CancellationToken c) => default; }
        internal sealed class First : INotificationHandler<Moved>, INotificationHandler<NotPartial>
        { public ValueTask Handle(Moved n, CancellationToken c) => default; public ValueTask Handle(NotPartial n, CancellationToken c) => default; }
        internal sealed class Second : INotificationHandler<Moved> { public ValueTask Handle(Moved n, CancellationToken c) => default; }
        """));

    private const string Calls = """
        using System.Linq;
        public sealed record Get : IQuery<string?>;
        public record Open : ICommand<int>;
        public sealed record Placed : INotification;
        public class Caller(ISender sender, IMediator mediator)
        {
            private sealed record Hidden : IQuery<int>;
            public void Intercepted(Get known, Placed placed, Open maybeDerived, CancellationToken c)
            {
                _ = sender.Send(known, c); _ = mediator.Send(new Get()); _ = this.sender.Send(cancellationToken: c, request: new Open());
                _ = mediator.Publish(placed, c); _ = sender.Send(maybeDerived, c); System.Func<object> usual = () => sender.Send(known, c);
            }
            private readonly ISender sender = sender;
            public void Unknown<T>(IQuery<int> any, object o, T generic, INotification notification, CancellationToken c) where T : IQuery<int>
            {
                _ = sender.Send(any, c); _ = sender.Send(o, c); _ = sender.Send(generic, c); _ = sender.Send(new Hidden(), c);
                _ = mediator.Publish(notification, c); _ = mediator.Publish(o, c); _ = mediator.Publish<INotification>(new Placed(), c); Send(new Get()); this.Send(new Get());
                Setup(s => s.Send(new Get(), c)); Setup(s => s.Send(Some<Open>(), c)); _ = from s in new[] { sender }.AsQueryable() select s.Send(new Get(), c);
            }
            public void Constrained<S, N>(S s, IQuery<int> any, N notification, CancellationToken c) where S : ISender where N : INotification
            {
                _ = s.Send(any, c); _ = s.Send(new Get(), c); _ = mediator.Publish(notification, c);
            }
            private static void Setup<R>(System.Linq.Expressions.Expression<System.Func<ISender, R>> call) { }
            private static T Some<T>() => default!;
            private void Send(Get other) { }
        }
        """;

    [Fact]
    public void Calls_of_the_mediator_are_intercepted()
        => Snapshot.Match(Compiler.Generate(Compiler.Create().AddSyntaxTrees(Compiler.Parse(Calls, 0, Compiler.WithInterceptors))));

    [Fact]
    public void Nothing_is_intercepted_without_the_setting() => Assert.Empty(Compiler.Generate(Calls));

    [Fact]
    public void Module_without_handlers() => Snapshot.Match(Compiler.Generate("[MediatorModule] public partial class Empty { }"));

    [Fact]
    public void Nothing_is_generated_without_a_module_or_a_behavior() => Assert.Empty(Compiler.Generate("public sealed record Get : IQuery<int>;"));

    [Fact]
    public void Output_does_not_depend_on_the_order_of_files() => Assert.Equal(Compiler.Generate(Application, Host), Compiler.Generate(Host, Application));

    [Fact]
    public void An_unrelated_edit_does_not_generate_again()
    {
        var token = TestContext.Current.CancellationToken;
        var before = Compiler.Create(Application, Host, "class Unrelated { }");
        var driver = Compiler.Driver(track: true).RunGenerators(before, token);
        var after = before.ReplaceSyntaxTree(before.SyntaxTrees[2], Compiler.Parse("class Unrelated { int _x; void M() { } }", 2));
        var result = driver.RunGenerators(after, token).GetRunResult().Results.Single();
        string[] steps = ["Handlers", "Behaviors"];
        Assert.All(steps, step => Assert.All(result.TrackedSteps[step].SelectMany(static s => s.Outputs), static o => Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged)));
        var outputs = result.TrackedOutputSteps.SelectMany(static s => s.Value).SelectMany(static s => s.Outputs).ToArray();
        Assert.Equal(6, outputs.Length);
        Assert.All(outputs, static o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    [Fact]
    public void A_related_edit_generates_again()
    {
        var token = TestContext.Current.CancellationToken;
        var before = Compiler.Create(Application, Host);
        var driver = Compiler.Driver(track: true).RunGenerators(before, token);
        var after = before.ReplaceSyntaxTree(before.SyntaxTrees[0], Compiler.Parse(Application.Replace("CancelHandler", "RenamedHandler", StringComparison.Ordinal), 0));
        var result = driver.RunGenerators(after, token).GetRunResult().Results.Single();
        Assert.Contains(result.TrackedOutputSteps.SelectMany(static s => s.Value).SelectMany(static s => s.Outputs), static o => o.Reason == IncrementalStepRunReason.Modified);
    }
}
