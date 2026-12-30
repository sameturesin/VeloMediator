# VeloMediator

[![CI](https://github.com/sameturesin/VeloMediator/actions/workflows/ci.yml/badge.svg)](https://github.com/sameturesin/VeloMediator/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/VeloMediator)](https://www.nuget.org/packages/VeloMediator)
[![.NET](https://img.shields.io/badge/.NET-10%20%7C%2011-512bd4)](#getting-started)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue)](LICENSE)

A mediator for .NET that finds your handlers at compile time, and a free, Apache-2.0 alternative to MediatR. Commands and queries are part of the type system, mistakes are build errors, and a scoped request costs less time and memory than with the libraries we measured.

```shell
dotnet add package VeloMediator
```

Still on MediatR 12? [A command line tool](#coming-from-mediatr) rewrites most of your code.

[Guide](docs/guide/README.md) · [Türkçe kılavuz](docs/tr/README.md) · [Samples](samples) · [Coming from MediatR](docs/guide/migrating-from-mediatr.md) · [Changelog](CHANGELOG.md)

> **Stable since `1.0.0`.** An update within 1.x needs no change in your code: [what exactly stays the same](docs/guide/compatibility.md). [What works](#status) lists all parts.

- [Why](#why)
- [Benchmarks](#benchmarks)
- [Getting started](#getting-started)
- [Messages and handlers](#messages-and-handlers)
- [Pipeline behaviors](#pipeline-behaviors)
- [Ready-made behaviors](#ready-made-behaviors)
- [Notifications](#notifications)
- [Streams](#streams)
- [Several projects](#several-projects)
- [Failing without exceptions](#failing-without-exceptions)
- [Lifetimes](#lifetimes)
- [Build errors instead of run-time surprises](#build-errors-instead-of-run-time-surprises)
- [Traces, metrics and a map of your messages](#traces-metrics-and-a-map-of-your-messages)
- [Testing your code](#testing-your-code)
- [Coming from MediatR](#coming-from-mediatr)
- [How it works](#how-it-works)
- [Status](#status)
- [Building the repository](#building-the-repository)

## Why

- **No assembly scanning and no reflection-based dispatch.** A source generator writes the registrations. Your application can be trimmed and published with native AOT.
- **Commands and queries are different types.** A behavior with `where TRequest : ICommand<TResponse>` runs for commands and never for queries. No marker interfaces of your own.
- **Forgotten and duplicate handlers do not compile.** So do handlers with the wrong response type.
- **A pipeline without closures.** `next` is a 16-byte value. A synchronous send through a singleton pipeline allocates nothing, with any number of behaviors.
- **Safe with scoped services.** Handlers are scoped by default, so a `DbContext` can be injected directly. Sending a scoped request from the root provider fails with an explanation instead of leaking.
- **Notifications without surprises.** Each notification type says how its handlers run: in order, all in spite of errors, in parallel, or in the background. Handlers that run at the same time never share a `DbContext`.
- **You can see what happens.** Traces and metrics are built in, and the build can write a map of all messages, handlers and behaviors.
- **Easy to debug.** The generated code is ordinary C# that you can open, and it contains no logic of your application.

## Benchmarks

One web request typically creates a scope, resolves the sender, sends one message and disposes the scope. This is what that costs:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/benchmarks/scoped-dark.svg">
  <img alt="Time and memory of one scoped request with 0, 3 and 6 behaviors for VeloMediator, Mediator 3.0.2 and MediatR 12.5.0" src="docs/benchmarks/scoped-light.svg">
</picture>

Calling the handler directly in the same scope takes 104 to 117 ns and 336 B, so most of the first group is the scope itself. The same for a notification:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/benchmarks/publish-dark.svg">
  <img alt="Time and memory of one scoped notification with 1 and 5 handlers for VeloMediator, Mediator 3.0.2 and MediatR 12.5.0" src="docs/benchmarks/publish-light.svg">
</picture>

The other extreme are singletons that return at once. Here only the dispatch is left, and nothing is allocated:

| Singleton | VeloMediator | Mediator 3.0.2 | MediatR 12.5.0 |
|---|---:|---:|---:|
| Send, 0 behaviors | **2.7 ns**, 0 B | 6.0 ns, 0 B | 69.1 ns, 200 B |
| Send, 3 behaviors | **8.1 ns**, 0 B | 13.3 ns, 0 B | 215.2 ns, 608 B |
| Send, 6 behaviors | **13.5 ns**, 0 B | 23.7 ns, 0 B | 315.6 ns, 944 B |
| Publish, 1 handler | **2.8 ns**, 0 B | 6.6 ns, 0 B | 104.6 ns, 288 B |
| Publish, 5 handlers | **14.4 ns**, 0 B | 35.7 ns, 0 B | 306.6 ns, 896 B |

Time to register everything, build the container and answer the first request in a new process that has loaded the diagnostics library of .NET, as every ASP.NET Core application does:

| Messages in the application | VeloMediator | Mediator 3.0.2 | MediatR 12.5.0 |
|---:|---:|---:|---:|
| 10 | **13.7 ms** | 15.2 ms | 17.9 ms |
| 500 | **49.2 ms** | 65.5 ms | 65.5 ms |

The add-on packages, against the same work written by hand:

| Package | What was measured | By hand | Package |
|---|---|---:|---:|
| Behaviors | Logging | 383 ns | 380 ns |
| Behaviors | Validation with FluentValidation | 1124 ns | 1330 ns |
| Behaviors | Caching, response found | 137 ns | 311 ns |
| AspNetCore | Result to a 200 response | 732 ns | 738 ns |
| EntityFrameworkCore | One row in a transaction, PostgreSQL | 0.95 ms | 0.94 ms |
| EntityFrameworkCore | The same with a message for later, PostgreSQL | 0.99 ms | 1.07 ms |

Read them with care:

- **Where we are slower:** without interceptors, for example in a debug build, a singleton send without behaviors takes about 3 to 4 ns longer than with Mediator. Up to `1.0.0-preview.3` this also applies to messages whose type the compiler does not know, such as a variable of the type `IRequest<T>`. Mediator also has a generated class that can be used instead of its interface. It sends to a singleton without behaviors in 1.2 ns.
- These are release builds, in which [interceptors](docs/guide/performance.md#3-interceptors-on-in-release-builds) are on. Debug builds leave them out.
- Mediator is singleton by default and recommends that for speed. The charts configure all three libraries with scoped handlers and transient behaviors, because handlers that use a `DbContext` need a scope.
- All of this is small next to a database call. Choose a mediator for its API and its safety first.
- Times come from a shared cloud machine and vary between runs. The memory columns are exact.
- The numbers above are from `1.0.0-preview.2`. A [comparison with the current code](docs/benchmarks/preview-4.md) on another, slower machine shows the same position against the other libraries. Only a message for later costs a little more now, about 0.04 ms with PostgreSQL there. What the newer features cost is on [a page of its own](docs/benchmarks/features.md).

[All results, the method and how to repeat them](docs/benchmarks/preview-2.md)

## Getting started

Requires .NET 10 or later:

```shell
dotnet add package VeloMediator
```

**1. Declare a module.** One partial class for each project that has handlers. The generator fills it in.

```csharp
using VeloMediator;

[MediatorModule]
public sealed partial class OrdersModule;
```

**2. Write a message and its handler.**

```csharp
public sealed record GetOrder(int Id) : IQuery<Order?>;

internal sealed class GetOrderHandler(OrdersDbContext db) : IRequestHandler<GetOrder, Order?>
{
    public async ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken) =>
        await db.Orders.FindAsync([request.Id], cancellationToken);
}
```

**3. Register the module and send.**

```csharp
builder.Services.AddMediator(m => m.AddModule<OrdersModule>());

app.MapGet("/orders/{id:int}", (int id, ISender sender, CancellationToken ct) => sender.Send(new GetOrder(id), ct));
```

Templates write the message and the handler for you:

```shell
dotnet new install VeloMediator.Templates@1.0.0
dotnet new velo-query -n GetOrder --response "Order?"
```

[Step by step, with a program to copy](docs/guide/getting-started.md) · [A complete application in its own repository](https://github.com/sameturesin/VeloMediator-CleanArchitecture): a small shop on the packages from nuget.org that uses every feature · Smaller samples here: [a small console program](samples/CoreSample), [three modules](samples/ModularSample), [a web API with EF Core in Clean Architecture](samples/CleanArchitecture), [an outbox with PostgreSQL](samples/OutboxSample)

## Messages and handlers

| Interface | Use it for |
|---|---|
| `ICommand<TResponse>` | Something that changes state |
| `IQuery<TResponse>` | Something that only reads |
| `IRequest<TResponse>` | Requests that are neither; the base of the other two |
| `INotification` | Something that happened; any number of handlers |
| `IStreamQuery<T>` | Many items, one at a time |

The first three are handled by `IRequestHandler<TRequest, TResponse>`. Messages can be classes, records or structs, and handlers can be internal.

For a request without a result, use `Unit`:

```csharp
public sealed record CancelOrder(int Id) : ICommand<Unit>;
```

If you only know the type at run time, for example when a message comes from a queue, send it as an object:

```csharp
object? response = await sender.Send((object)message, cancellationToken);
```

## Pipeline behaviors

A behavior wraps the handler. Call `next.Invoke` to continue, or return without calling it to stop the request there.

```csharp
public sealed class TimingBehavior<TRequest, TResponse>(ILogger<TimingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(
        TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var response = await next.Invoke(request, cancellationToken);
        logger.LogInformation("{Request} took {Elapsed}", typeof(TRequest).Name, Stopwatch.GetElapsedTime(start));
        return response;
    }
}
```

The order of registration is the order of execution, outermost first:

```csharp
builder.Services.AddMediator(m =>
{
    m.AddModule<OrdersModule>();
    m.AddBehavior(typeof(TimingBehavior<,>));      // where TRequest : IRequest<TResponse>  -> every request
    m.AddBehavior(typeof(TransactionBehavior<,>)); // where TRequest : ICommand<TResponse>  -> commands only
});
```

- The constraint decides which messages a behavior sees. Your own interfaces work too, for example `where TRequest : IAuditable`.
- `next` can be invoked more than once, so a behavior can retry.
- Behaviors and the handler are created when the pipeline reaches them. A behavior that answers early never creates the handler or its dependencies.

## Ready-made behaviors

`VeloMediator.Behaviors` contains the behaviors that most applications need. The message says what it wants:

```csharp
[RequirePermission("orders.read")]
[Cached(CacheScope.User, ExpirationSeconds = 60, Tags = ["orders"])]
public sealed record GetOrders(int Page) : IQuery<Result<OrderList>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))
    .AddBehavior(typeof(AuditBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>))      // FluentValidation
    .AddBehavior(typeof(AuthorizationBehavior<,>))
    .AddBehavior(typeof(CachingBehavior<,>))         // HybridCache
    .AddBehavior(typeof(CircuitBreakerBehavior<,>))  // leaves a broken service alone
    .AddBehavior(typeof(ResilienceBehavior<,>)));    // timeouts; retries for queries
```

The dangerous mistakes do not compile: a permission that no behavior checks, a cached query that does not say whose data it holds, and a cache in front of the permission check. The content of messages never reaches the log. [More](docs/guide/ready-made-behaviors.md)

`VeloMediator.AspNetCore` turns a failure into a ProblemDetails response, for minimal APIs and controllers. [More](docs/guide/aspnetcore.md)

### EF Core: transactions, outbox, idempotency

`VeloMediator.EntityFrameworkCore` runs each command in one transaction. The type of an event says when its handlers run, and a stored message is written in the same commit as your data:

```csharp
builder.Services.AddMediatorDatabase<ShopDb>();
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(TransactionBehavior<,>))     // commit on success, take back on failure
    .AddBehavior(typeof(IdempotencyBehavior<,>)));   // the second click gets the first answer

public sealed record PlaceOrder(string IdempotencyKey, string Product) : ICommand<Result<int>>, IIdempotent;

public sealed record OrderPlaced(string Product) : IDomainEvent;       // handled inside the transaction

[MessageName("orders.receipt-due.v1")]
public sealed record ReceiptDue(Guid OrderId) : IOutboxMessage;        // stored, then delivered after the commit
```

Messages are delivered **at least once**. Several servers share the work, failed handlers are repeated with growing pauses, and the changes that a handler makes in the database happen once. Tested on real SQL Server and PostgreSQL, with processes that are killed in the middle of the work. [More](docs/guide/efcore.md)

A command can also run by a schedule, on one server at a time: `services.AddRecurringCommand("shop.clean-up", "0 2 * * *", at => new CleanUp(at))`. [More](docs/guide/efcore.md#recurring-commands)

### Tools for AI models

`VeloMediator.AI` offers chosen queries to an AI model, with the permissions of the user who talks to it:

```csharp
[AITool("Finds one order by its number.")]
[RequirePermission("orders.read")]                 // without a rule for the callers it does not compile
public sealed record GetOrder(int Id) : IQuery<Result<Order>>;

builder.Services.AddMediatorTools();
var options = new ChatOptions { Tools = [.. services.GetMediatorTools()] }; // Microsoft.Extensions.AI
```

[More](docs/guide/ai-tools.md)

## Notifications

```csharp
[NotificationStrategy(PublishStrategy.Parallel)] // optional
public sealed record OrderPlaced(int OrderId) : INotification;

internal sealed class SendReceipt(IMailer mailer) : INotificationHandler<OrderPlaced>
{
    public async ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) =>
        await mailer.SendReceipt(notification.OrderId, cancellationToken);
}

await publisher.Publish(new OrderPlaced(order.Id), cancellationToken);
```

| Strategy | Handlers run | In the scope of | When one fails |
|---|---|---|---|
| `Sequential` (default) | one after the other | the publisher | the rest does not run |
| `SequentialContinueOnError` | one after the other | the publisher | the rest runs, then `AggregateException` |
| `Parallel` | at the same time | their own | the rest runs, then `AggregateException` |
| `Background` | after `Publish` returned | their own | it is logged |

Background work waits in a bounded queue in memory. It is drained at shutdown, but **lost if the process crashes**. [More about notifications](docs/guide/notifications.md)

## Streams

```csharp
public sealed record ExportOrders(int Year) : IStreamQuery<OrderRow>;

await foreach (var row in sender.Stream(new ExportOrders(2026), cancellationToken)) { ... }
```

The handler implements `IStreamQueryHandler<ExportOrders, OrderRow>` and returns an `IAsyncEnumerable<OrderRow>`. Notifications and streams have behaviors of their own, `INotificationBehavior<T>` and `IStreamBehavior<TQuery, T>`, registered with the same `AddBehavior`. [More about streams](docs/guide/streams.md), also [live in the browser](docs/guide/streams.md#live-in-the-browser-server-sent-events) with server-sent events

## Several projects

Every project with handlers has its own module, and its messages and handlers may be `internal`. The application chooses the modules and the behaviors:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddModule<BillingModule>()
    .AddBehavior(typeof(LoggingBehavior<,>)));
```

A module that is referenced but not added is a build warning. A behavior also runs for the internal messages of a module. Only a behavior with a constraint of its own, such as `where TRequest : IAuditable`, needs one more line, because the application cannot name internal messages. The build fails if you forget it:

```csharp
[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
public sealed partial class OrdersModule;
```

[samples/ModularSample](samples/ModularSample) shows an application with three modules.

## Failing without exceptions

Keep your own result type and implement two small interfaces on it:

```csharp
public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public Failure? Failure { get; }
    public static Result<T> FromFailure(Failure failure) => new(failure);
    // ...
}
```

A behavior can now answer for any request, without knowing its response type:

```csharp
return next.Fail(new Failure(FailureKind.Validation, "invalid", "The name is missing."));
```

If the response type does not implement `IFailureResult`, `Fail` throws a `RequestFailedException` that carries the same failure.

## Lifetimes

| Part | Default | Change it with |
|---|---|---|
| Handler | Scoped | `[HandlerLifetime(Lifetime.Singleton)]` on the handler |
| Behavior | Transient | `m.AddBehavior(typeof(TimingBehavior<,>), ServiceLifetime.Singleton)` |
| `ISender` | Transient | Fixed. It is one small object without state |

A transient behavior may use scoped services, and it is cheaper than a scoped one: the container does not have to remember it. Choose scoped only when a behavior keeps state between two sends in one scope.

## Build errors instead of run-time surprises

| Code | You get it when |
|---|---|
| [VMED001](docs/diagnostics/VMED001.md) | a request has no handler |
| [VMED002](docs/diagnostics/VMED002.md) | a request has several handlers |
| [VMED003](docs/diagnostics/VMED003.md) | a handler returns another type than its request declares |
| [VMED004](docs/diagnostics/VMED004.md) | a request declares several response types |
| [VMED005](docs/diagnostics/VMED005.md) | a handler cannot be registered, for example because it is private |
| [VMED006](docs/diagnostics/VMED006.md) | the module class is not a valid partial class |
| [VMED007](docs/diagnostics/VMED007.md) | a project has several modules |
| [VMED008](docs/diagnostics/VMED008.md) | `AddBehavior` gets something other than a `typeof(...)` literal |
| [VMED009](docs/diagnostics/VMED009.md) | the type arguments of a behavior do not follow from the request and its response |
| [VMED013](docs/diagnostics/VMED013.md) | something that is not a request is sent |
| [VMED014](docs/diagnostics/VMED014.md) | a singleton takes a scoped service, such as a `DbContext` |
| [VMED020](docs/diagnostics/VMED020.md) | a behavior cannot reach an internal message of a module |
| [VMED021](docs/diagnostics/VMED021.md) | something that is not a notification is published |
| [VMED024](docs/diagnostics/VMED024.md) | one type is a request and a notification at once |
| [VMED025](docs/diagnostics/VMED025.md) | a message requires a permission, but nothing checks it |
| [VMED027](docs/diagnostics/VMED027.md) | something that is not a query, or has no key, is marked as cached |
| [VMED029](docs/diagnostics/VMED029.md) | the cache would answer before the permission is checked |
| [VMED032](docs/diagnostics/VMED032.md) | a domain event would leave its transaction |
| [VMED033](docs/diagnostics/VMED033.md) | a stored message has no permanent name |
| [VMED035](docs/diagnostics/VMED035.md) | a command has an idempotency key, but nothing looks at it |

There are also warnings, for example when a handler does not pass on its `CancellationToken`, when a query calls `SaveChanges`, or when a referenced module is not added. [All codes](docs/diagnostics/README.md)

Every code links to a page with an example and its fix. The messages are also available in Turkish.

## Traces, metrics and a map of your messages

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource("VeloMediator"))
    .WithMetrics(m => m.AddMeter("VeloMediator"));
```

Every message gets an activity and a duration. The content of messages and the text of exceptions are never recorded. Nothing is allocated while nobody listens.

With `<VeloMediatorMessageMap>true</VeloMediatorMessageMap>` the build also writes a table of all messages, for people and as JSON for tools. A part of [the one of a sample](samples/ModularSample/App/message-map.md):

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `PlaceOrder` | `Result<int>` | `PlaceOrderHandler` | LoggingBehavior<br>ValidationBehavior | `OrderPlaced` |

Commit it, and a review shows how the flow of messages changes. [More](docs/guide/observing.md)

## Testing your code

Handlers and behaviors are plain classes, so create them with `new`. For everything else there is `VeloMediator.Testing`:

```csharp
// A class that sends messages, with answers that you choose
var mediator = new FakeMediator();
mediator.Setup((GetOrder query) => new Order(query.Id, "keyboard"));
await new OrdersController(mediator).Get(7);
mediator.ShouldHaveSent<GetOrder>(q => q.Id == 7);

// The real pipeline, with a recorder
services.AddMediator(m => m.AddModule<OrdersModule>());
services.RecordMessages();
await provider.SendInScope(new PlaceOrder("keyboard"));
provider.GetRequiredService<MessageRecorder>().ShouldHavePublished<OrderPlaced>();
```

[More, also with `WebApplicationFactory`](docs/guide/testing.md)

## Coming from MediatR

A command line tool rewrites messages, handlers, behaviors, registrations and package references of a MediatR 12 solution, and lists what needs a decision:

```shell
dotnet tool install --global VeloMediator.Migration
velomediator-migrate            # only shows what would change
velomediator-migrate --write    # changes the files
```

| MediatR 12 | VeloMediator |
|---|---|
| `Task<T> Handle(...)` | `ValueTask<T> Handle(...)` |
| `await next()` | `await next.Invoke(request, cancellationToken)` |
| `RegisterServicesFromAssembly(...)` | `[MediatorModule]` class and `AddModule<T>()` |
| `IRequest` | `IRequest<Unit>` or `ICommand<Unit>` |
| `AddOpenBehavior(typeof(X<,>))` | `AddBehavior(typeof(X<,>))` |
| Handlers are transient | Handlers are scoped |

[The migration guide](docs/guide/migrating-from-mediatr.md) goes through it step by step. This table comes from public documentation and from the behavior of version 12.5.0.

## How it works

For each project, the generator writes the other half of the module class: one typed registration for each handler. The host then builds one table from message type to pipeline for each service provider. A pipeline is a chain of small objects, built on the first send of its message, that know how to get a behavior or handler but never hold a scoped one.

Nothing that belongs to a service provider is kept in a static field. Two hosts in one process, as in integration tests, do not affect each other.

To read the generated code, set `EmitCompilerGeneratedFiles` to `true` in your project and look under `obj`. The reasons behind the design, with the alternatives we measured, are in the [architecture decisions](docs/adr/README.md).

## Status

| Feature | State |
|---|---|
| Commands, queries, requests, `Send(object)` | Works |
| Behaviors, including constraints | Works |
| Notifications with four strategies, streams, behaviors for both | Works |
| Build errors and warnings VMED001 to VMED042 | Works |
| Native AOT and trimming | Works |
| Several projects with internal messages in one application | Works |
| Failures without exceptions for your own `Result` type | Works |
| Code fixes: partial module, missing module, missing token | Works |
| Traces, metrics, message map | Works |
| Interceptors for the shortest path, on in release builds | Works |
| Test helpers and `dotnet new` templates | Works |
| Ready-made logging, validation, authorization, feature switches, audit, caching, timeouts, retries and circuit breaker | Works |
| Generic handlers for every type that fits their constraint | Works |
| Logging and time limits for stream queries | Works |
| ProblemDetails for ASP.NET Core | Works |
| EF Core transactions and domain events; outbox with delayed and ordered messages, inbox and idempotency on SQL Server and PostgreSQL | Works |
| Recurring commands, audit table, warnings for changed stored messages | Works |
| Queries as tools for AI models | Works |
| A tool that rewrites a MediatR 12 solution | Works |

Details are in the [plan](docs/PLAN.md) and the [overview of the public API](docs/api/PUBLIC-API.md).

## Building the repository

You need the .NET 11 SDK and the .NET 10 runtime.

```shell
dotnet build VeloMediator.slnx
dotnet test --solution VeloMediator.slnx
```

The EF Core tests start SQL Server and PostgreSQL in Docker, and they fail without it. `VeloMediator.WithoutDatabaseTests.slnf` leaves them out.

[How well it is tested](docs/quality.md): coverage, mutation score, and what the tests do not notice.

Issues and questions are welcome. Pull requests from outside are not merged until a contributor agreement is in place, see [CONTRIBUTING](CONTRIBUTING.md). Report security problems [privately](SECURITY.md).

## License

Copyright (c) 2026 Samet ÜRESİN. Licensed under [Apache-2.0](LICENSE). VeloMediator is not affiliated with or endorsed by MediatR, Lucky Penny Software or the Mediator project.
