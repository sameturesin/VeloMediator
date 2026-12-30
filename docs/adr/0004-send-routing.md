# ADR 0004: Send routing

Status: accepted. Table implemented in Stage 1, interceptors in Stage 3, on by default in optimized builds since 1.0.0-preview.2, for messages of unknown type since 1.0.0-preview.4

## Decision

- `Send` and `Publish` look up the message type in a table that belongs to the provider. The pipeline of a message is built on its first use.
- The table is a small open-addressing hash table keyed by the type handle. It is filled once and then only read. Its size is chosen so that in an application of ordinary size no two messages share a place.
- In optimized builds, the generator intercepts the calls of `Send<TResponse>` and `Publish<TNotification>`, also when the compiler does not know the type of the message. In debug builds it does not, so that every step is visible there. `<VeloMediatorInterceptors>` with `true` or `false` in a project decides for all its builds.

## Why

`ISender.Send<TResponse>` is a generic method of an interface. .NET has to look up its address on every call, and that takes longer than everything VeloMediator does after it. Every library with this shape of API pays the same. Only an interceptor avoids it, because it replaces the call at compile time. It also saves reading the type of the message, because its place in the table is known. The current numbers are in [the newest measurement](../benchmarks/preview-4.md).

Until 1.0.0-preview.1 a project had to ask for interceptors, because they add a second code path and one more frame while debugging. Both reasons are answered differently now: all runtime tests run on both paths, and debug builds stay as they were. A setting that nearly nobody finds does not make an application faster.

## How the interceptor works

- When the argument has a class or struct as its type, the place in the table is known. A variable may hold an object of a derived type, so `DirectSend` compares the exact type first and otherwise calls the sender as usual.
- For all other calls, such as one with an `IRequest<T>` or one inside of generic code, there is one generic method, `SendAny` or `PublishAny`. It reads the type of the message, but still avoids the search for the address of the method, which takes longer than the rest.
- `DirectSend.Send` first tests `sender is Mediator`. Any other `ISender`, such as a fake in a test, is called normally. The same happens while somebody listens to telemetry.
- Calls inside an expression tree are left alone. A mocking library reads the original method from it: `mock.Setup(m => m.Send(It.IsAny<GetOrder>(), default))`.
- `DirectSend` has no state. A static cache for each message type would be faster still, but it would mix the providers of one process (ADR 0005).
- All runtime tests are compiled a second time with interceptors (`tests/VeloMediator.Interceptor.Tests`).

## Facts

Interceptors are supported from SDK 9.0.2xx, and a project opts in through `InterceptorsNamespaces` (Roslyn documentation, `docs/features/interceptors.md`). The generator reads that property from the parse options, so it needs no option of its own.
