# ADR 0007: Failure contract

Status: accepted, implemented in Stage 2

## Problem

A validation behavior must return a failed response without an exception, for any `Result` type, and must also run for messages whose response has no failure form. A constraint `where TResponse : IFailureResult<TResponse>` would exclude the latter. Calling a static abstract member on an unconstrained `TResponse` needs reflection.

## Decision

- `IFailureResult<TSelf>` has one static abstract method, `FromFailure(Failure)`.
- The module generator sees the response type. When it implements the contract, the generated handler step overrides `Fail` and calls it. No delegate and no reflection.
- A behavior writes `return next.Fail(failure);`. If the response has no failure form, `Fail` throws `RequestFailedException`, which carries the same `Failure`.
- The message of the exception has only the kind and the code. The texts of a failure may repeat what a user typed, and exceptions are logged.
- In a unit test, `RequestPipeline.From(next, Result<T>.FromFailure)` supplies the same.
