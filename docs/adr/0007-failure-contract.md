# ADR 0007: Failure contract

Status: design only. Stage 2 verifies it.

## Problem

A validation behavior must return a failed response without an exception, for any `Result` type, and must also run for messages whose response has no failure form. A constraint `where TResponse : IFailureResult<TResponse>` would exclude the latter. Calling a static abstract member on an unconstrained `TResponse` needs reflection.

## Decision

- `IFailureResult<TSelf>` has one static abstract method, `FromFailure(Failure)`.
- The module generator sees the response type. When it implements the contract, the generated registration passes a delegate that calls it.
- A behavior writes `return next.Fail(failure);`. If the response has no failure form, `Fail` throws `RequestFailedException`, which carries the same `Failure`.
