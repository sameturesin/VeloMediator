"""Writes one console project for each library and message count. Usage: python3 generate.py <output directory>"""
import pathlib, sys
out = pathlib.Path(sys.argv[1]); core = pathlib.Path(__file__).resolve().parent.parent
DI = '<PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />'
LIBS = {
    "Velo": (f'<ProjectReference Include="{core}/Core/Core.csproj" /><ProjectReference Include="{core}/Generator/Generator.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />',
        "using VeloMediator;", "IRequest<Pong>", "ValueTask<Pong>", "new(new Pong())",
        "where Q : IRequest<R> { public ValueTask<R> Handle(Q q, RequestPipeline<Q, R> n, CancellationToken c) => n.Invoke(q, c); }",
        "s.AddMediator(m => { m.AddModule<M>(); m.AddBehavior(typeof(B1<,>)); m.AddBehavior(typeof(B2<,>)); m.AddBehavior(typeof(B3<,>)); });", "[MediatorModule] public sealed partial class M;"),
    "Mediator": ('<PackageReference Include="Mediator.SourceGenerator" Version="3.0.2" PrivateAssets="all" /><PackageReference Include="Mediator.Abstractions" Version="3.0.2" />',
        "using Mediator;", "IRequest<Pong>", "ValueTask<Pong>", "new(new Pong())",
        "where Q : IMessage { public ValueTask<R> Handle(Q q, MessageHandlerDelegate<Q, R> n, CancellationToken c) => n(q, c); }",
        "s.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped); s.AddScoped(typeof(IPipelineBehavior<,>), typeof(B1<,>)); s.AddScoped(typeof(IPipelineBehavior<,>), typeof(B2<,>)); s.AddScoped(typeof(IPipelineBehavior<,>), typeof(B3<,>));", ""),
    "MediatR": ('<PackageReference Include="MediatR" Version="[12.5.0]" />',
        "using MediatR;", "IRequest<Pong>", "Task<Pong>", "Task.FromResult(new Pong())",
        "where Q : notnull { public Task<R> Handle(Q q, RequestHandlerDelegate<R> n, CancellationToken c) => n(c); }",
        "s.AddMediatR(c => { c.Lifetime = ServiceLifetime.Scoped; c.RegisterServicesFromAssembly(typeof(Pong).Assembly); c.AddOpenBehavior(typeof(B1<,>), ServiceLifetime.Scoped); c.AddOpenBehavior(typeof(B2<,>), ServiceLifetime.Scoped); c.AddOpenBehavior(typeof(B3<,>), ServiceLifetime.Scoped); });", ""),
}
for lib, (refs, using, req, ret, value, behavior, setup, extra) in LIBS.items():
    for count in (10, 500):
        d = out / f"{lib}{count}"; d.mkdir(parents=True, exist_ok=True)
        (d / f"{lib}{count}.csproj").write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><NoWarn>$(NoWarn);MSG0005</NoWarn></PropertyGroup><ItemGroup>{refs}{DI}</ItemGroup></Project>')
        messages = "\n".join(f"public sealed record Q{i} : {req}; public sealed class H{i} : IRequestHandler<Q{i}, Pong> {{ public {ret} Handle(Q{i} q, CancellationToken c) => {value}; }}" for i in range(count))
        behaviors = "\n".join(f"public sealed class B{i}<Q, R> : IPipelineBehavior<Q, R> {behavior}" for i in (1, 2, 3))
        (d / "Program.cs").write_text(f'''{using}
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
var start = Stopwatch.GetTimestamp();
var s = new ServiceCollection();
{setup}
using var p = s.BuildServiceProvider();
using (var scope = p.CreateScope()) await scope.ServiceProvider.GetRequiredService<ISender>().Send(new Q1());
Console.WriteLine(Stopwatch.GetElapsedTime(start).TotalMilliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
public sealed class Pong;
{extra}
{behaviors}
{messages}
''')
