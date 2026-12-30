# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## 1.1.0 - 2026-12-31

Nothing changes for existing code, and the database needs no migration.

### Added
- `[CircuitBreaker]` and `CircuitBreakerBehavior`: requests to a service that keeps failing are refused at once for a while, with the failure code `circuit.open` ([guide](docs/guide/ready-made-behaviors.md#circuit-breaker))
- Guide and sample: a stream query [live in the browser](docs/guide/streams.md#live-in-the-browser-server-sent-events) with server-sent events

### Changed
- Clearer descriptions and tags on nuget.org, and a page of its own for each add-on package

## 1.0.0 - 2026-12-30

The first stable version. From here on, an update within 1.x needs no change in your code. Coming from 1.0.0-preview.4, build your projects again; the database needs no migration.

### Added
- What stays compatible within 1.x: [versions and compatibility](docs/guide/compatibility.md) (ADR 0029)
- Measurements of [what the newer features cost](docs/benchmarks/features.md)

### Changed
- `AddToOutbox(message)` returns the identifier of the message, like the overload with a time. Existing calls stay as they are, but projects that use it must be compiled again. Passed as a method group to an `Action`, it must become a lambda: `m => db.AddToOutbox(m)`

### Fixed
- **A process could end with a stack overflow** when two threads published the same notification for the first time in the same moment. This is in all previews
- PostgreSQL: with old table statistics, ordered outbox messages (`IOrderedMessage`) were delivered more than ten times more slowly ([measurement](docs/benchmarks/features.md#ordered-delivery))

## 1.0.0-preview.4 - 2026-12-30

Applications with an outbox need a migration: see [moving from 1.0.0-preview.3](docs/guide/efcore.md#moving-from-100-preview3).

### Added
- `VeloMediator.AspNetCore`: `AddHttpRequestUser` takes the user from the claims, `AddClaimPermissions` and `AddPolicyPermissions` answer `[RequirePermission]`
- Messages of the outbox for later: `AddToOutbox(message, deliverAt)`, and `CancelOutboxMessageAsync`
- `GetOutboxStatusAsync` and the metrics `velomediator.outbox.messages` and `velomediator.outbox.oldest_waiting` show what is not delivered
- `RetryAllOutboxMessagesAsync` revives all messages that were given up
- **Generic handlers**, such as `WriteHistory<T> : INotificationHandler<EntityCreated<T>> where T : IEntity`, are registered at compile time for every type that fits. `[ModuleHandler]` names further ones. Diagnostics VMED036 and VMED037
- `IOrderedMessage`: outbox messages with the same key are delivered one after the other. **The outbox needs a migration**
- Outbox messages remember the user and the group, and give them to an `IRequestUser` that implements `IRestorableRequestUser`. The one of `AddHttpRequestUser` does
- `[RequireFeature]`, `FeatureBehavior`, `StreamFeatureBehavior` and `IFeatureSwitches` switch requests off while the application runs
- `HybridCache.InvalidateTagsAsync` clears cached responses on all servers that share a distributed cache
- `ICurrentTransaction`: work that waits for the commit
- `DeliverOutboxAsync` delivers without a worker, for tests and for programs that are started from time to time
- **A warning when a change of an outbox message breaks messages that are already stored.** `stored-messages.txt` beside the project holds their form. Diagnostics VMED038 to VMED040
- **Recurring commands**: `AddRecurringCommand("shop.cleanup", "0 2 * * *", at => new CleanUp())` sends a command by a schedule, on one server at a time. **Needs a new table**
- A ready-made audit table: `AddAuditWriter<TContext>()` and `modelBuilder.AddAuditTable()`. **Needs a new table**
- `StreamLoggingBehavior` and `StreamTimeoutBehavior` for stream queries
- **New package `VeloMediator.AI`**: queries with `[AITool]` are tools for AI models, through Microsoft.Extensions.AI and the Model Context Protocol, with the permissions of the user. Diagnostics VMED041 and VMED042
- Tag `velomediator.failure.kind` on traces and metrics for a request that failed without an exception

### Changed
- Interceptors also replace calls with a message whose type the compiler does not know, such as a variable of the type `IRequest<T>`, and calls in generic code. For a singleton without behaviors, such a send takes less than half the time ([measurements](docs/benchmarks/preview-4.md#messages-whose-type-the-compiler-does-not-know))
- `IPermissionChecker`, `PermissionResult`, `IAuditWriter`, `AuditEntry` and `AuditOutcome` moved to `VeloMediator.Abstractions`. Namespace and compiled programs stay as they are
- A `RequestFailedException` marks an activity as an error only for the kinds `Unexpected` and `Unavailable`. A request that is not valid is no error of the application
- Logs, traces, metrics, audit entries and stored keys name the type arguments of a generic message, and no assembly versions. For a generic message, the inbox and the idempotency keys of the old version are not recognized

### Fixed
- With several servers and a distributed cache, a server could answer with a cached response that a command on another server had made invalid, until the response expired
- A command inside another command cleared the cache before the commit, so a query at that moment could store the old data again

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
