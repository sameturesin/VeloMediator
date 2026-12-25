# ADR 0005: Lifetimes and isolation

Status: accepted, implemented in Stage 1

## Decision

- Handlers and behaviors are scoped by default. `[HandlerLifetime]` changes one handler; `AddBehavior` takes a lifetime.
- The mediator is transient. It is one small object that holds the current `IServiceProvider`. Transient, not scoped, so that a singleton service may hold a sender for messages whose whole pipeline is singleton.
- Sending a message with any scoped part from the root provider throws and explains what to do. The check runs in production too, where the container's own scope validation is normally off.
- Everything that belongs to a provider (table, pipelines, cached singletons) is held by a singleton of that provider. Statics hold only facts about types.
- Handlers are resolved when the pipeline reaches them. A failing constructor affects only its own message, nothing is cached, and the next call tries again. A behavior that answers early (cache, validation) never creates the handler or its `DbContext`.

## Evidence

`HostA` checks a constructor that fails once and then succeeds, a refused root send, and 200 parallel sends over two providers in one process.

## Consequences

The root check compares provider references, which is how the Microsoft container behaves. With another container it may not detect the root; that container's own rules then apply.

## Change in Stage 1: behaviors are transient by default

The container stores every scoped instance in a dictionary under a lock and disposes it later. A transient behavior skips that and can use the same scoped services. With six behaviors, a request took 339 ns and 512 B with transient behaviors, and 722 ns and 872 B with scoped ones. Handlers stay scoped: there is only one for each request, and one instance for each scope is what people expect of code that uses a `DbContext`.

A behavior that keeps state between two sends in one scope must be registered as scoped.

The root provider has its own view of the table. It throws unless the whole pipeline is singleton, so the normal path does not pay for the check.
