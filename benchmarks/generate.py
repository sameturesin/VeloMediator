#!/usr/bin/env python3
"""Writes one project for each library, lifetime and message count into contenders/.

A project per combination is needed because source generators work per project: the number of messages and, for Mediator,
the lifetime are fixed when the project compiles. The measured messages, handlers and behaviors are the same everywhere.
"""
import pathlib

here = pathlib.Path(__file__).resolve().parent
DI = '<PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />'
VELO = ('<ProjectReference Include="../../../src/VeloMediator/VeloMediator.csproj" />'
        '<ProjectReference Include="../../../src/VeloMediator.Generator/VeloMediator.Generator.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />')
MEDIATOR = ('<PackageReference Include="Mediator.SourceGenerator" Version="3.0.2" PrivateAssets="all" />'
            '<PackageReference Include="Mediator.Abstractions" Version="3.0.2" />')
MEDIATR = '<PackageReference Include="MediatR" Version="[12.5.0]" />'  # the last Apache-2.0 release


def write(name, references, source):
    folder = here / "contenders" / name
    folder.mkdir(parents=True, exist_ok=True)
    (folder / f"{name}.csproj").write_text(
        f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><NoWarn>$(NoWarn);MSG0005</NoWarn></PropertyGroup><ItemGroup>{references}{DI}</ItemGroup></Project>\n')
    (folder / "Source.cs").write_text(source)


def messages(count, value_task, attribute=""):
    task, sync = ("ValueTask<Pong>", "new(Pong.Value)") if value_task else ("Task<Pong>", "Task.FromResult(Pong.Value)")
    handler = lambda message, body, a="": (f"public sealed record {message} : IRequest<Pong>;\n"
        f"{a}public sealed class {message}Handler : IRequestHandler<{message}, Pong> {{ {body} }}\n")
    is_async = f"public async {task} Handle(PingAsync r, CancellationToken ct) {{ await Task.Yield(); return Pong.Value; }}"
    result = "public sealed class Pong { public static readonly Pong Value = new(); }\n"
    result += handler("Ping", f"public {task} Handle(Ping r, CancellationToken ct) => {sync};", attribute)
    result += handler("PingAsync", is_async, attribute)
    note_task, note_sync = ("ValueTask", "default") if value_task else ("Task", "Task.CompletedTask")
    for listeners in (1, 5):
        result += f"public sealed record Note{listeners} : INotification;\n"
        for i in range(listeners):
            result += (f"{attribute}public sealed class Note{listeners}Handler{i} : INotificationHandler<Note{listeners}> "
                       f"{{ public {note_task} Handle(Note{listeners} n, CancellationToken ct) => {note_sync}; }}\n")
    for i in range(count - 2):
        result += handler(f"Filler{i}", f"public {task} Handle(Filler{i} r, CancellationToken ct) => {sync};", attribute)
    return result


def behaviors(declaration):
    return "".join(declaration.replace("B#", f"B{i}") + "\n" for i in range(1, 7))


for count in (10, 500):
    for lifetime in ("Singleton", "Scoped"):
        attribute = "[HandlerLifetime(Lifetime.Singleton)] " if lifetime == "Singleton" else ""
        adds = "".join(f"        if (behaviors >= {i}) m.AddBehavior(typeof(B{i}<,>), behaviorLifetime);\n" for i in range(1, 7))
        write(f"Velo{lifetime}{count}", VELO, f"""using Microsoft.Extensions.DependencyInjection;
using VeloMediator;
namespace Contenders.Velo{lifetime}{count};
[MediatorModule] public sealed partial class Module;
public static class Setup
{{
    public static ServiceProvider Build(int behaviors, ServiceLifetime behaviorLifetime) => new ServiceCollection().AddMediator(m =>
    {{
        m.AddModule<Module>();
{adds}    }}).BuildServiceProvider();

    // This project has no interceptors, so this is how a call from a library without them arrives.
    public static void SendAsLibrary(ISender sender, IRequest<Pong> request, int n) {{ for (var i = 0; i < n; i++) {{ _ = sender.Send(request).Result; }} }}
}}
{behaviors("public sealed class B#<Q, R> : IPipelineBehavior<Q, R> where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> next, CancellationToken ct) => next.Invoke(q, ct); }")}{messages(count, True, attribute)}""")
        write(f"Mediator{lifetime}{count}", MEDIATOR, f"""using Mediator;
using Microsoft.Extensions.DependencyInjection;
[assembly: MediatorOptions(Namespace = "Contenders.Mediator{lifetime}{count}.Generated", ServiceLifetime = ServiceLifetime.{lifetime})]
namespace Contenders.Mediator{lifetime}{count};
public static class Setup
{{
    private static readonly Type[] All = [typeof(B1<,>), typeof(B2<,>), typeof(B3<,>), typeof(B4<,>), typeof(B5<,>), typeof(B6<,>)];
    public static ServiceProvider Build(int behaviors, ServiceLifetime behaviorLifetime)
    {{
        IServiceCollection s = new ServiceCollection();
        s.AddMediator();
        foreach (var b in All.Take(behaviors)) s.Add(new(typeof(IPipelineBehavior<,>), b, behaviorLifetime));
        return s.BuildServiceProvider();
    }}
}}
{behaviors("public sealed class B#<Q, R> : IPipelineBehavior<Q, R> where Q : IMessage { public ValueTask<R> Handle(Q q, MessageHandlerDelegate<Q, R> next, CancellationToken ct) => next(q, ct); }")}{messages(count, True)}""")
    write(f"MediatR{count}", MEDIATR, f"""using MediatR;
using Microsoft.Extensions.DependencyInjection;
namespace Contenders.MediatR{count};
public static class Setup
{{
    private static readonly Type[] All = [typeof(B1<,>), typeof(B2<,>), typeof(B3<,>), typeof(B4<,>), typeof(B5<,>), typeof(B6<,>)];
    public static ServiceProvider Build(int behaviors, ServiceLifetime lifetime, ServiceLifetime behaviorLifetime) => new ServiceCollection().AddMediatR(c =>
    {{
        c.Lifetime = lifetime;
        c.RegisterServicesFromAssembly(typeof(Pong).Assembly);
        foreach (var b in All.Take(behaviors)) c.AddOpenBehavior(b, behaviorLifetime);
    }}).BuildServiceProvider();
}}
{behaviors("public sealed class B#<Q, R> : IPipelineBehavior<Q, R> where Q : notnull { public Task<R> Handle(Q q, RequestHandlerDelegate<R> next, CancellationToken ct) => next(ct); }")}{messages(count, False)}""")
