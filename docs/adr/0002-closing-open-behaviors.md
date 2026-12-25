# ADR 0002: Closing open generic behaviors

Status: accepted, implemented in Stage 1

## Problem

The host adds `LoggingBehavior<,>`. It must also run for messages of modules that were compiled earlier, including internal messages the host cannot name. `MakeGenericType` is not safe with native AOT.

## Options

1. The host generates one closed type for each public message, as the brief proposes. Internal messages need extra declarations for every behavior.
2. Double dispatch through a generic virtual method. The module knows the message, the host knows the behavior.

## Decision

Option 2 where C# allows it, option 1 for the rest.

- **Behaviors constrained only by message kind** (none, `IRequest<R>`, `ICommand<R>`, `IQuery<R>`): the host generates one small class with `Close<TRequest, TResponse>()`. The module calls it with its own types. It works for internal messages and needs nothing from the module.
- **Any other constraint** (`where TRequest : IAuditable`, `where TResponse : IFailureResult<TResponse>`): C# cannot state such a constraint on the shared method, so the generator evaluates it at compile time for each message.
  - Messages the host can access are decided in the host.
  - For internal messages the module declares `[ModuleBehavior(typeof(AuditBehavior<,>))]`. It only supplies type information. Order and activation stay with the host.
  - Without that declaration the host gets a compile error. At run time an undecided pair throws. It is never skipped silently.
- The argument of `AddBehavior` must be a `typeof(...)` literal; anything else is a compile error.
- Closed behaviors are created when a message is sent for the first time, not at startup.

## Native AOT finding

The Microsoft container refuses to close an open generic registration over a value type when dynamic code is unavailable, for example for `IQuery<int>`. For messages whose response is a value type, the closed behaviors are registered explicitly. Other messages use the single open registration.

## Evidence

`HostA` publishes with native AOT without trim or AOT warnings, and all its checks pass, including an internal message, a struct response and an `int` response.

## Consequences

- Host behaviors are found by a module initializer that fills a static catalog. The catalog holds facts about types only; which behaviors run, and in which order, belongs to each provider. It keeps types alive, so a host in a collectible load context will not unload. We accept and document that.
- The prototype accepts behaviors with exactly two type parameters in the order request, response. Stage 2 adds other shapes or a diagnostic.
- The error for an internal message is reported even when the constraint would exclude it, because the host may not see enough to decide. Stage 2 should record message interfaces in the manifest to narrow this.

## Settled in Stage 2

- A behavior may have any shape whose type arguments follow from the request and its response: `B<TRequest, TValue> : IPipelineBehavior<TRequest, Result<TValue>>`, `B<TRequest> : IPipelineBehavior<TRequest, Unit>`, or a class for one request. The generator works out the arguments for each request. Anything else is `VMED009`.
- The host reads internal requests from the manifest. When the constraints exclude one, it records that by name and nothing is needed. When they include it, the module must declare the behavior, otherwise `VMED020`.
- `AddMediator` closes such behaviors once at startup, so a missing decision fails there and not on the first send. Behaviors without constraints of their own cannot fail and are still closed on the first send.
