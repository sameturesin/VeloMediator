# ADR 0004: Send routing

Status: accepted. Table implemented in Stage 1, interceptors in Stage 3

## Decision

- `Send` and `Publish` look up the message type in a table that belongs to the provider. The pipeline of a message is built on its first use.
- The table is a small open-addressing hash table keyed by the type handle. It is filled once and then only read. It replaced the `FrozenDictionary` of Stage 0.
- The normal path has no interceptor. `<VeloMediatorInterceptors>true</VeloMediatorInterceptors>` turns them on for a project.

## Why

Without behaviors, a singleton send is a few nanoseconds slower than with Mediator. What is left is reading the type of the message and one table lookup. An interceptor removes both: the compiler knows the type at the call, so the place in the table is computed in advance. Then we are the faster one. The current numbers are in [the newest measurement](../benchmarks/preview-2.md).

It stays opt-in, because it adds a second code path and frames that are harder to follow while debugging. A request that touches a database takes thousands of times longer than the difference.

## How the interceptor works

- The generator intercepts only calls whose argument has a sealed or value type, because only then is the exact type known.
- `DirectSend.Send` first tests `sender is Mediator`. Any other `ISender`, such as a fake in a test, is called normally. The same happens while somebody listens to telemetry.
- `DirectSend` has no state. A static cache for each message type would be faster still, but it would mix the providers of one process (ADR 0005).
- All runtime tests are compiled a second time with interceptors (`tests/VeloMediator.Interceptor.Tests`).

## Facts

Interceptors are supported from SDK 9.0.2xx, and a project opts in through `InterceptorsNamespaces` (Roslyn documentation, `docs/features/interceptors.md`). The generator reads that property from the parse options, so it needs no option of its own.
