# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## Unreleased

### Added
- `VeloMediator.AspNetCore`: `AddHttpRequestUser` takes the user from the claims, `AddClaimPermissions` and `AddPolicyPermissions` answer `[RequirePermission]`
- Messages of the outbox for later: `AddToOutbox(message, deliverAt)`, and `CancelOutboxMessageAsync`
- `GetOutboxStatusAsync` and the metrics `velomediator.outbox.messages` and `velomediator.outbox.oldest_waiting` show what is not delivered
- `RetryAllOutboxMessagesAsync` revives all messages that were given up
- `DeliverOutboxAsync` delivers without a worker, for tests and for programs that are started from time to time
- Tag `velomediator.failure.kind` on traces and metrics for a request that failed without an exception

### Changed
- `IPermissionChecker` and `PermissionResult` moved to `VeloMediator.Abstractions`. Namespace and compiled programs stay as they are
- A `RequestFailedException` marks an activity as an error only for the kinds `Unexpected` and `Unavailable`. A request that is not valid is no error of the application

## 1.0.0-preview.3 - 2026-12-29

The code is the same as in 1.0.0-preview.2.

### Added
- The package pages link to the [sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture)

## 1.0.0-preview.2 - 2026-12-28

### Added
- Activity `Deliver ...` for each delivery of an outbox message, around the handler and its transaction

### Changed
- Interceptors are on in optimized builds and off in debug builds. Until now a project had to ask for them. `<VeloMediatorInterceptors>false</VeloMediatorInterceptors>` turns them off
- Interceptors also cover calls whose message type is not sealed
- `Publish` with several handlers, the lookup of a message, and the start of an application are faster ([measurements](docs/benchmarks/preview-2.md))

### Fixed
- An outbox message that came from the handler of another outbox message started a new trace instead of continuing the first one
- With interceptors, a call inside an expression tree was replaced, which a mocking library such as Moq would not have understood
- The warning about background notifications that are lost in a shutdown could miss one that had just left the queue

## 1.0.0-preview.1 - 2026-12-28

The first preview. Everything is new:

### Added
- Commands, queries and requests with handlers found at compile time; modules for solutions with several projects
- Pipeline behaviors for requests, notifications and streams, selected by their constraints
- Notifications with four strategies: sequential, continue on error, parallel, background
- Streams
- Failures without exceptions for your own result type
- Diagnostics VMED001 to VMED035 in English and Turkish, with code fixes for three of them
- Traces and metrics under the name `VeloMediator`
- Opt-in interceptors for `Send` and `Publish`
- Opt-in message map as Markdown and JSON
- `VeloMediator.Behaviors`: logging, FluentValidation, authorization, audit, caching with HybridCache, timeouts and retries
- `VeloMediator.AspNetCore`: failures as ProblemDetails for minimal APIs, controllers and unhandled exceptions
- `VeloMediator.EntityFrameworkCore`: one transaction for each command, domain events, outbox and inbox, idempotent commands
- `VeloMediator.Testing`: fake mediator, message recorder, scope helpers
- `VeloMediator.Templates`: `velo-module`, `velo-command`, `velo-query`, `velo-notification`
- `VeloMediator.Migration`: a command line tool that rewrites a MediatR 12 solution
