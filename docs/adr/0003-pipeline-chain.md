# ADR 0003: Pipeline chain

Status: accepted for Stage 1, pending approval of the plan

## Problem

MediatR creates a delegate and a closure for each behavior on every call. We want no allocation that grows with the number of behaviors, also for scoped pipelines, and a simple signature for behavior authors.

## Options measured (`docs/benchmarks/stage-0.md`)

| Shape | Singleton, 6 behaviors | Scoped, 6 behaviors | Signature |
|---|---|---|---|
| Delegate `next(message, ct)` | 0 B | 1552 B | Simple |
| Object chain behind an interface | 0 B | 1128 B | Simple |
| Struct generic chain | 0 B | 912 B | `Handle<TNext>(...) where TNext : struct, ...` |
| **Linked nodes and a struct cursor** | 0 B | 952 B, including the mediator itself | Simple |

The delegate and object chains are fast when built once, but they hold behavior instances and so must be rebuilt in every scope.

## Decision

- Each message has a chain of nodes, built once for each provider. A node knows how to get its behavior; it never holds a scoped object.
- `next` is a readonly struct with two references: the next node and the current `IServiceProvider`. Nothing is allocated for the chain in any lifetime. A first version used an array and an index (24 bytes); two references were faster in the same benchmark.
- Behaviors are resolved when the pipeline reaches them.
- `next` is immutable, so a retry behavior may invoke it several times.
- Behavior signature: `Handle(request, next, ct)` with `await next.Invoke(request, ct)`. A struct cannot be called like a delegate, hence `Invoke`.
- `IRequest<TResponse>` is invariant. With `out TResponse`, `Send<object>(IRequest<string>)` would compile and then fail at run time.
