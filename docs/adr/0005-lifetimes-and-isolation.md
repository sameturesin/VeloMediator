# ADR 0005: Lifetimes and isolation

Status: accepted for Stage 1, pending approval of the plan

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
