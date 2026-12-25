# ADR 0004: Send routing

Status: accepted, implemented in Stage 1

## Decision

- `Send` looks up the message type in a table that belongs to the provider. The pipeline of a message is built on its first send.
- The table is a small open-addressing hash table keyed by the type handle. It is filled once and then only read. It replaced the `FrozenDictionary` of Stage 0.
- The normal path has no interceptor. An opt-in one is planned for Stage 3.

## Why

Without behaviors, a singleton send takes 10.8 ns against 7.3 ns for Mediator (`docs/benchmarks/stage-1.md`). This is the one target that the table misses. What is left is reading the type of the message and one table lookup. Mediator uses a type switch when there are few messages; with 500 messages both libraries are about equal.

A prototype of what an interceptor would call saved about 7 ns in Stage 0. It would close the gap, but it adds a build property, a second code path to test, and frames that are harder to follow while debugging. A request that touches a database takes thousands of times longer than the difference, so nobody should get that complexity without asking for it.

## Rule for the interceptor

It tests the sender first: `sender is Mediator` takes the short path, any other `ISender` is called normally. `HostA` checks that a fake sender receives the call on both paths.

## Facts

Interceptors are supported from SDK 9.0.2xx, and a project opts in through `InterceptorsNamespaces` (Roslyn documentation, `docs/features/interceptors.md`).
