# VeloMediator

A mediator for .NET that finds your handlers at compile time, and a free, Apache-2.0 alternative to MediatR. Commands and queries are part of the type system, mistakes are build errors, and there is no reflection-based dispatch. Works with native AOT and trimming. Requires .NET 10 or later.

```shell
dotnet add package VeloMediator
```

```csharp
using VeloMediator;

builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>)));

app.MapGet("/orders/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetOrder(id), ct));

[MediatorModule]
public sealed partial class ShopModule; // one for each project with handlers; the generator writes the rest

public sealed record GetOrder(int Id) : IQuery<Order?>;

internal sealed class GetOrderHandler(ShopDbContext db) : IRequestHandler<GetOrder, Order?>
{
    public async ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken) =>
        await db.Orders.FindAsync([request.Id], cancellationToken);
}
```

- Commands, queries, streams, and notifications with four strategies: sequential, continue on error, parallel, background
- Pipeline behaviors chosen by their constraints, so a transaction behavior can run for commands only
- Failures without exceptions for your own result type
- Modules for solutions with several projects; handlers stay `internal`
- Traces and metrics for OpenTelemetry, without the content of messages

## Coming from MediatR

A command line tool rewrites the messages, handlers, behaviors and registrations of a MediatR 12 solution. It shows the changes first and writes only when you ask:

```shell
dotnet tool install --global VeloMediator.Migration
velomediator-migrate            # only shows what would change
velomediator-migrate --write    # changes the files
```

[The migration guide](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/migrating-from-mediatr.md) also lists what behaves differently.

## Packages

| Package | Use it for |
|---|---|
| `VeloMediator` | The application, and every project with handlers |
| `VeloMediator.Abstractions` | Projects that only contain messages |
| `VeloMediator.Behaviors` | Logging, validation, authorization, audit, feature switches, caching, timeouts, retries and circuit breaker |
| `VeloMediator.AspNetCore` | Failures as ProblemDetails responses |
| `VeloMediator.EntityFrameworkCore` | Transactions, domain events, outbox, idempotent commands, recurring commands |
| `VeloMediator.AI` | Queries as tools for AI models |
| `VeloMediator.Testing` | A fake mediator and a message recorder for tests |
| `VeloMediator.Templates` | `dotnet new velo-command` and others |
| `VeloMediator.Migration` | A command line tool that moves a solution from MediatR 12 |

[Getting started](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/getting-started.md) ·
[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Guide](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/README.md) ·
[Türkçe](https://github.com/sameturesin/VeloMediator/blob/main/docs/tr/README.md) ·
[Benchmarks](https://github.com/sameturesin/VeloMediator#benchmarks) ·
[Coming from MediatR](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/migrating-from-mediatr.md)

Apache-2.0. Not affiliated with or endorsed by MediatR, Lucky Penny Software or the Mediator project.
