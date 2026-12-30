# ADR 0024: Generic handlers are closed at compile time

Status: accepted

## Context

`class Audit<T> : INotificationHandler<EntityCreated<T>>` was an error (VMED005). Closing it at run time needs `MakeGenericType`, which native AOT does not allow in general, and an error would only appear when the message is sent.

## Decision

- The generator registers `Audit<T>` for every type that fulfills its constraints and that the project of the handler can name: concrete, not generic, from this project or a referenced one.
- That needs one type parameter that occurs in the message, and a constraint outside of the namespaces `System` and `Microsoft`. `where T : IEquatable<T>` would mean half of the framework. Only assemblies that know the type of the constraint are read.
- `[ModuleHandler(typeof(Audit<Invoice>))]` on the module covers the rest: types that only this project knows, several type parameters, no constraint.
- A request can have one handler. One that is written for `Get<Order>` replaces the generic one in the same project. Between projects, two handlers stay an error (VMED002), because nobody could see which one wins.
- Two modules may name the same closed handler of a notification. It is registered once.

**Rejected: closing handlers for the messages that the code creates.** An entity raises `new EntityCreated<Order>()` in the domain project, and the project with the handler cannot see the inside of its methods. The handler would be missing without any sign.

## Consequences

- Names in logs, traces, the inbox and the keys of caches and idempotency use the form `Shop.Audit`1[Shop.Order]`. `Type.FullName` contains the version of each assembly, so the inbox would have forgotten everything with each release.
- The message map lists closed handlers, but not what a generic handler publishes.
- An open generic outbox message would give one name to several types. That is still refused when the application starts.

## Not detected

A notification that an entity raises and that has no handler for this type. Where `Publish` or `Send` is called directly, it is reported.
