# ADR 0004: Send routing

Status: accepted for Stage 1, pending approval of the plan

## Decision

- `Send` looks up the message type in a `FrozenDictionary` that belongs to the provider. The pipeline of a message is built on its first send.
- No interceptor in Stage 1.

## Why no interceptor yet

A prototype of what an interceptor would call, an index for each message type into an array of the provider, saved about 7 ns without behaviors (4.8 against 12.0 ns). A request that touches a database takes far longer than that. An interceptor also adds a build property, a second code path to test, and frames that are harder to follow while debugging.

Without it, one target is missed: singleton without behaviors is about 5 ns slower than Mediator. Stage 3 first tries to make the table path cheaper. If the gap remains, an interceptor is added as an opt-in feature.

## Rule if it is added

It tests the sender first: `sender is Mediator` takes the short path, any other `ISender` is called normally. `HostA` checks that a fake sender receives the call on both paths.

## Facts

Interceptors are supported from SDK 9.0.2xx, and a project opts in through `InterceptorsNamespaces` (Roslyn documentation, `docs/features/interceptors.md`).
