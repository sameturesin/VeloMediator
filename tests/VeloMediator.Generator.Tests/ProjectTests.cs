using Microsoft.CodeAnalysis;

namespace VeloMediator.Generator.Tests;

/// <summary>An application that references other projects. Everything is checked with full assemblies and with reference assemblies.</summary>
public sealed class ProjectTests
{
    private const string Kernel = """
        namespace Kernel;
        public interface IAuditable;
        public sealed class Log<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        public sealed class Audit<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R>, IAuditable { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
        """;

    private const string Handle = "{ public ValueTask<int> Handle(Q q, CancellationToken c) => default; }";

    private static string Orders(string attributes = "", string secret = ", Kernel.IAuditable", string more = "") => $$"""
        namespace Orders;
        [MediatorModule{{attributes}}] public sealed partial class OrdersModule;
        public sealed record Place : ICommand<int>, Kernel.IAuditable;
        internal sealed class PlaceHandler : IRequestHandler<Place, int> {{Handle.Replace("Q q", "Place q", StringComparison.Ordinal)}}
        internal static class Outer { internal sealed record Secret : IQuery<int>{{secret}}; }
        internal sealed class SecretHandler : IRequestHandler<Outer.Secret, int> {{Handle.Replace("Q q", "Outer.Secret q", StringComparison.Ordinal)}}
        {{more}}
        """;

    private static string Host(string setup) => $"static class Host {{ static void Add(IServiceCollection s) => s.AddMediator(m => {{ {setup} }}); }}";

    private static async Task<string[]> Analyze(bool asReference, string host, string orders, string? contracts = null)
    {
        var kernel = Compiler.Project("Kernel", asReference, [], Kernel);
        MetadataReference[] projects = [kernel, Compiler.Project("Orders", asReference, [kernel], orders)];
        if (contracts is not null)
        {
            projects = [.. projects, Compiler.Project("Contracts", asReference, [], contracts)];
        }

        return [.. (await Compiler.Analyze(Compiler.Create("Host", projects, [host]))).Select(static d => d.Id)];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_referenced_module_that_is_not_added_is_reported(bool asReference)
        => Assert.Equal(["VMED011"], await Analyze(asReference, Host(""), Orders()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_permission_of_an_internal_message_in_another_project_must_be_checked(bool asReference)
    {
        const string Check = " [Honors(typeof(RequirePermissionAttribute))] public sealed class Check<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }";
        var orders = Orders().Replace("internal sealed record Secret", "[RequirePermission(\"x\")] internal sealed record Secret", StringComparison.Ordinal);
        Assert.Equal(["VMED025"], await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>();"), orders));
        Assert.Empty(await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Check<,>));") + Check, orders));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_behavior_without_constraints_needs_nothing_from_the_module(bool asReference)
        => Assert.Empty(await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Log<,>));"), Orders()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_constrained_behavior_on_an_internal_request_is_an_error(bool asReference)
        => Assert.Equal(["VMED020"], await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Audit<,>));"), Orders()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_module_can_declare_the_behavior(bool asReference)
        => Assert.Empty(await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Audit<,>));"), Orders(", ModuleBehavior(typeof(Kernel.Audit<,>))")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_internal_request_that_the_constraints_exclude_needs_no_declaration(bool asReference)
        => Assert.Empty(await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Audit<,>));"), Orders(secret: "")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_public_request_of_a_module_without_any_handler_is_found_by_the_application(bool asReference)
        => Assert.Equal(["VMED001"], await Analyze(asReference, Host("m.AddModule<Orders.OrdersModule>();"), Orders(more: "public sealed record Forgotten : IQuery<int>;")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_handler_may_be_in_another_project_than_its_request(bool asReference)
        => Assert.Empty(await Analyze(
            asReference,
            Host("m.AddModule<Orders.OrdersModule>().AddModule<HostModule>();") + " [MediatorModule] public sealed partial class HostModule; internal sealed class H : IRequestHandler<Orders.Elsewhere, int> " + Handle.Replace("Q q", "Orders.Elsewhere q", StringComparison.Ordinal),
            Orders(more: "public sealed record Elsewhere : IQuery<int>;")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_modules_that_handle_one_request_are_reported(bool asReference)
        => Assert.Equal(["VMED002"], await Analyze(
            asReference,
            Host("m.AddModule<Orders.OrdersModule>().AddModule<HostModule>();") + " [MediatorModule] public sealed partial class HostModule; internal sealed class H : IRequestHandler<Orders.Place, int> " + Handle.Replace("Q q", "Orders.Place q", StringComparison.Ordinal),
            Orders()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_of_a_contracts_project_is_checked_where_it_is_sent(bool asReference)
    {
        const string Contracts = "namespace Contracts; public sealed record Ask : IQuery<int>;";
        var setup = Host("m.AddModule<Orders.OrdersModule>();");
        Assert.Empty(await Analyze(asReference, setup, Orders(), Contracts));
        Assert.Equal(["VMED001"], await Analyze(asReference, setup + " public class Caller { public ValueTask<int> Call(ISender s) => s.Send(new Contracts.Ask()); }", Orders(), Contracts));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Listeners_in_several_projects_are_welcome(bool asReference)
        => Assert.Empty(await Analyze(
            asReference,
            Host("m.AddModule<Orders.OrdersModule>().AddModule<HostModule>();") + " [MediatorModule] public sealed partial class HostModule; internal sealed class H : INotificationHandler<Orders.Placed> { public ValueTask Handle(Orders.Placed n, CancellationToken c) => default; }",
            Orders(more: "public sealed record Placed : INotification; internal sealed class PlacedHandler : INotificationHandler<Placed> { public ValueTask Handle(Placed n, CancellationToken c) => default; }")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_internal_notification_needs_a_declaration_too(bool asReference)
        => Assert.Equal(["VMED020"], await Analyze(
            asReference,
            Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Note<>));") + " public class Note<N> : INotificationBehavior<N> where N : class, INotification { public ValueTask Handle(N n, NotificationPipeline<N> next, CancellationToken c) => next.Invoke(n, c); }",
            Orders(more: "internal sealed record Placed : INotification; internal sealed class PlacedHandler : INotificationHandler<Placed> { public ValueTask Handle(Placed n, CancellationToken c) => default; }")));

    /// <summary>A handler for all entities in a shared project, and entities in two others.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_generic_handler_reaches_the_types_of_other_projects(bool asReference)
    {
        const string Made = "public interface IEntity; public sealed record Made<T> : INotification; public sealed record Get<T> : IQuery<int>, IAuditable;";
        const string All = "public sealed class All<T> : INotificationHandler<Made<T>> where T : IEntity { public ValueTask Handle(Made<T> n, CancellationToken c) => default; }";
        var kernel = Compiler.Project("Kernel", asReference, [], Kernel + Made + All);
        var domain = Compiler.Project("Domain", asReference, [kernel], "namespace Domain; public sealed class Order : Kernel.IEntity; internal sealed class Secluded : Kernel.IEntity;");
        var orders = Compiler.Project("Orders", asReference, [kernel, domain], Orders(
            ", ModuleHandler(typeof(Kernel.All<Domain.Order>)), ModuleBehavior(typeof(Kernel.Audit<,>))",
            more: "internal sealed class Line : Kernel.IEntity; internal sealed class GetAll<T> : IRequestHandler<Kernel.Get<T>, int> where T : Kernel.IEntity " + Handle.Replace("Q q", "Kernel.Get<T> q", StringComparison.Ordinal)));
        const string Send = " public class Caller { public ValueTask<int> Call(ISender s) => s.Send(new Kernel.Get<Domain.Order>()); }";
        MetadataReference[] projects = [kernel, domain, orders];
        var host = Compiler.Create("Host", projects, [Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Audit<,>));") + Send]);
        Assert.Empty(await Compiler.Analyze(host));

        var map = Compiler.Generate(host, map: true);
        Assert.Contains("| `Get<Order>` | `int` | `GetAll<Order>` | Audit |", map, StringComparison.Ordinal);
        Assert.Contains("| `Get<Line>` | `int` | `GetAll<Line>` | Audit |", map, StringComparison.Ordinal);
        Assert.Contains("| `Made<Order>` | `All<Order>` |", map, StringComparison.Ordinal);
        Assert.DoesNotContain("Secluded", map, StringComparison.Ordinal);
    }

    [Fact]
    public void The_message_map_covers_all_modules()
    {
        var kernel = Compiler.Project("Kernel", true, [], Kernel);
        var orders = Compiler.Project("Orders", true, [kernel], Orders(more: """
            public sealed record Placed(int Id) : INotification;
            public sealed record Ship(int Id) : ICommand<int>;
            internal sealed class ShipHandler(IPublisher publisher) : IRequestHandler<Ship, int>
            { public async ValueTask<int> Handle(Ship q, CancellationToken c) { await publisher.Publish(new Placed(q.Id), c); return 1; } }
            """));
        var application = Compiler.Create("Host", [kernel, orders], [
            Host("m.AddModule<Orders.OrdersModule>().AddModule<HostModule>().AddBehavior(typeof(Outer<,>)).AddBehavior(typeof(Kernel.Audit<,>));"),
            """
            [MediatorModule] public sealed partial class HostModule;
            public sealed class Outer<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken c) => next.Invoke(q, c); }
            [NotificationStrategy(PublishStrategy.Background)] public sealed record Told : INotification;
            internal sealed class Tell(IMediator mediator) : INotificationHandler<Orders.Placed> { public ValueTask Handle(Orders.Placed n, CancellationToken c) => mediator.Publish(new Told(), c); }
            internal sealed class Second : INotificationHandler<Orders.Placed>, INotificationHandler<Told>
            { public ValueTask Handle(Orders.Placed n, CancellationToken c) => default; public ValueTask Handle(Told n, CancellationToken c) => default; }
            """]);
        var text = Compiler.Generate(application, map: true);
        Snapshot.Match(text[text.IndexOf("/*markdown", StringComparison.Ordinal)..]);
        using var json = System.Text.Json.JsonDocument.Parse(text[(text.IndexOf("/*json", StringComparison.Ordinal) + 6)..text.IndexOf("json*/", StringComparison.Ordinal)]);
        Assert.Equal("Host", json.RootElement.GetProperty("application").GetString());
    }

    [Fact]
    public void The_generated_code_of_an_application_with_modules_compiles()
    {
        var kernel = Compiler.Project("Kernel", true, [], Kernel);
        var orders = Compiler.Project("Orders", true, [kernel], Orders(secret: ""));
        var application = Compiler.Create("Host", [kernel, orders], [Host("m.AddModule<Orders.OrdersModule>().AddBehavior(typeof(Kernel.Audit<,>));")]);
        Snapshot.Match(Compiler.Generate(application));
    }
}
