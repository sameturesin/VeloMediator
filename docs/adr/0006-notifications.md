# ADR 0006: Notifications

Status: accepted, implemented in Stage 3

## Decision

- Each notification type chooses a strategy with `[NotificationStrategy]`. The default is sequential and stops at the first error.
- Parallel and background handlers each get their own DI scope, because `DbContext` is not thread safe.
- Notification behaviors wrap **each handler call**, not the whole publish. Only then does a scoped behavior share the scope of the handler it wraps.
- Handlers match the exact notification type. A handler for a base type or an interface gets the warning VMED023.
- The table entry of a notification belongs to all modules: each adds its handlers to it, in the order of `AddModule`.

## Background

- One bounded `Channel`, read by one hosted service, one notification after another. When it is full, `Publish` waits. A handler that publishes from the background while the queue is full does the work itself, because waiting for itself would never end.
- `StopAsync` of the host drains the queue within a time limit and logs how many notifications are left. Disposing the provider without a host cannot drain: the container refuses new scopes by then. It stops the work and logs the number.
- Work is lost if the process crashes. Work that must not be lost belongs in the outbox (Stage 5).
- An application without background notifications has no queue and no hosted service.

## Performance

The sequential path calls an array of steps and allocates nothing for singleton handlers. Parallel and background allocate a scope and a task for each handler; safety is worth more there.

## Dependency

The hosted service needs `Microsoft.Extensions.Hosting.Abstractions`, which fits the allowed `Microsoft.Extensions.*.Abstractions` rule.
