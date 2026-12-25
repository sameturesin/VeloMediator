# Several projects

Each project with handlers has one module. Its handlers stay `internal`, and so may its messages.

```csharp
// Orders project
[MediatorModule]
public sealed partial class OrdersModule;
```

The application names the modules and the behaviors:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<OrdersModule>()
    .AddModule<BillingModule>()
    .AddBehavior(typeof(LoggingBehavior<,>)));
```

Another application, for example a worker, can use the same modules with other behaviors.

## What the build checks

- A referenced module that is not added is a warning ([VMED011](../diagnostics/VMED011.md)). A code fix adds it.
- A public message without a handler in any project is an error in the application ([VMED001](../diagnostics/VMED001.md)).
- Two modules that handle the same request are an error ([VMED002](../diagnostics/VMED002.md)).

## Behaviors with their own constraint and internal messages

`LoggingBehavior` above runs for all messages, internal ones included. A behavior such as

```csharp
public sealed class AuditBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IAuditable
```

is different. The generator has to write code that names each message, and the application cannot name an internal one. So the module does it:

```csharp
[MediatorModule]
[ModuleBehavior(typeof(AuditBehavior<,>))]
public sealed partial class OrdersModule;
```

This only prepares the behavior. Whether it runs, and in which order, is still decided by `AddBehavior` in the application. If the line is missing, the build fails ([VMED020](../diagnostics/VMED020.md)); the behavior is never skipped silently.

## How modules talk to each other

- **Ask:** a public query in the other module, for example `GetPrice`.
- **Tell:** publish a notification. The other module listens; neither knows the handlers of the other.

[samples/ModularSample](../../samples/ModularSample) shows both, and [samples/CleanArchitecture](../../samples/CleanArchitecture) does the same in a web API.

Next: [traces, metrics and the message map](observing.md)
