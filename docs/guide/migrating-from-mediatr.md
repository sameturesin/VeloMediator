# Migrating from MediatR

This guide is for MediatR 12. It comes from the public documentation and from the behavior of version 12.5.0. VeloMediator is not affiliated with MediatR or Lucky Penny Software.

Most of the work is mechanical, and the compiler finds what you miss. By hand you can go project by project: both libraries can be registered in one application while you move. Their interfaces have the same names, so use only one of the two namespaces in each file.

## The tool does most of it

```bash
dotnet tool install --global VeloMediator.Migration --prerelease
cd MySolution
velomediator-migrate            # shows what would change, writes nothing
velomediator-migrate --write    # changes the files
```

It rewrites messages, handlers, behaviors, `AddMediatR`, package references and global usings of all C# projects in the folder. Pre- and post-processors become behaviors. It keeps your formatting and comments.

`--write` needs a Git repository without uncommitted changes. Look at `git diff` afterwards; `git restore .` and `git clean` on the added module files take it back.

In Razor files it changes only the `@using` and `@inject` directives. What it cannot decide, it lists with file and line, and in registration code it leaves a `TODO VeloMediator` comment. It reads the text of the code without compiling it, so build the solution next, and then run your tests. [Behavior that differs](#what-behaves-differently) is worth reading in any case.

`--commands-and-queries` also turns `IRequest` into `ICommand` or `IQuery` when the name of the message ends with `Command` or `Query`.

The steps below are what the tool does, for reading its diff or for moving by hand.

## 1. Exchange the package

```diff
- <PackageReference Include="MediatR" Version="12.5.0" />
+ <PackageReference Include="VeloMediator" Version="..." />
```

Replace `using MediatR;` with `using VeloMediator;`.

## 2. Add a module and change the registration

```diff
- services.AddMediatR(c => c.RegisterServicesFromAssembly(typeof(PlaceOrder).Assembly));
+ services.AddMediator(m => m.AddModule<OrdersModule>());
```

```csharp
[MediatorModule]
public sealed partial class OrdersModule; // in each project that has handlers
```

## 3. Handlers return `ValueTask`

```diff
  internal sealed class GetOrderHandler(ShopDbContext db) : IRequestHandler<GetOrder, Order?>
  {
-     public async Task<Order?> Handle(GetOrder request, CancellationToken cancellationToken)
+     public async ValueTask<Order?> Handle(GetOrder request, CancellationToken cancellationToken)
          => await db.Orders.FindAsync([request.Id], cancellationToken);
  }
```

Handlers without `async` replace `Task.FromResult(x)` with `ValueTask.FromResult(x)`, or with `new(x)`.

A caller that keeps the result of `Send` to await it twice, or passes it to `Task.WhenAll`, needs `.AsTask()`.

## 4. Requests without a response

```diff
- public sealed record CancelOrder(int Id) : IRequest;
- internal sealed class CancelOrderHandler : IRequestHandler<CancelOrder>
+ public sealed record CancelOrder(int Id) : ICommand<Unit>;
+ internal sealed class CancelOrderHandler : IRequestHandler<CancelOrder, Unit>
  {
-     public async Task Handle(CancelOrder request, CancellationToken cancellationToken)
+     public async ValueTask<Unit> Handle(CancelOrder request, CancellationToken cancellationToken)
      {
          // ...
+         return Unit.Value;
      }
  }
```

## 5. Say what is a command and what is a query

`IRequest<T>` still works, so this step can wait. It pays off when a behavior is for commands only:

```diff
- public sealed record PlaceOrder(string Product) : IRequest<int>;
+ public sealed record PlaceOrder(string Product) : ICommand<int>;
```

## 6. Behaviors

```diff
  public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<TRequest> logger) : IPipelineBehavior<TRequest, TResponse>
-     where TRequest : notnull
+     where TRequest : IRequest<TResponse>
  {
-     public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
+     public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
      {
          logger.LogInformation("...");
-         return await next();
+         return await next.Invoke(request, cancellationToken);
      }
  }
```

```diff
- c.AddOpenBehavior(typeof(LoggingBehavior<,>));
+ m.AddBehavior(typeof(LoggingBehavior<,>));
```

If a behavior was registered directly in the container with `services.AddTransient(typeof(IPipelineBehavior<,>), ...)`, move it into `AddMediator`. VeloMediator does not look for behaviors in the container.

## 7. Notifications

```diff
- public Task Handle(OrderPlaced notification, CancellationToken cancellationToken)
+ public ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken)
```

Instead of a publisher for the whole application, each notification chooses its [strategy](notifications.md#four-strategies). `ForeachAwaitPublisher`, the default there, corresponds to `Sequential`. `TaskWhenAllPublisher` corresponds to `Parallel`, except that each handler now gets a scope of its own.

## 8. Streams

| MediatR | VeloMediator |
|---|---|
| `IStreamRequest<T>` | `IStreamQuery<T>` |
| `IStreamRequestHandler<TRequest, T>` | `IStreamQueryHandler<TQuery, T>` |
| `sender.CreateStream(request, ct)` | `sender.Stream(query, ct)` |
| `IStreamPipelineBehavior<TRequest, T>` | `IStreamBehavior<TQuery, T>` |

## What has no counterpart

| MediatR | Instead |
|---|---|
| `IRequestPreProcessor`, `IRequestPostProcessor` | A behavior with code before or after `next.Invoke`. The tool writes it |
| `IRequestExceptionHandler`, `IRequestExceptionAction` | A behavior with `try` and `catch` |
| Handlers for a base type of a notification | A [notification behavior](notifications.md#good-to-know), or one handler interface for each type |
| Generic handlers, `class H<T> : IRequestHandler<Get<T>, T>` | The same class, with a constraint of your own such as `where T : IEntity` (after 1.0.0-preview.3). See [one handler for many types](messages.md#one-handler-for-many-types) |

## What behaves differently

- **Handlers are scoped, not transient.** Two sends in one scope get the same handler object. Handlers without fields of their own do not notice.
- **There must be a scope.** `Send` from the root provider throws, unless the handler and all its behaviors are singletons.
- **Validation at build time.** Errors that appeared with the first request now stop the build. Expect a few in the first one.

## Checklist

- [ ] The build has no `VMED` errors or warnings
- [ ] Each behavior runs where it ran before; the [message map](observing.md#message-map) shows it for the whole application
- [ ] The integration tests pass
- [ ] `MediatR` is gone from the project files, also as a transitive reference: `dotnet list package --include-transitive`
