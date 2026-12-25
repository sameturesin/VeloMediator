# ADR 0006: Notifications

Status: design only. Not prototyped; Stage 3 verifies it.

## Decision

- Each notification type chooses a strategy with `[NotificationStrategy]`. The default is sequential and stops at the first error.
- Parallel and background handlers each get their own DI scope, because `DbContext` is not thread safe.
- Notification behaviors wrap **each handler call**, not the whole publish. Only then does a scoped behavior share the scope of the handler it wraps.
- Background work goes to a bounded `Channel` read by a hosted service. When it is full, `Publish` waits. The queue is drained at shutdown, within a time limit. Work is lost if the process crashes; work that must not be lost belongs in the outbox.
- Handlers match the exact notification type. Handlers for a base type or interface are not supported in v1 and get a diagnostic.

## Open point

The hosted service needs `Microsoft.Extensions.Hosting.Abstractions`. It fits the allowed `Microsoft.Extensions.*.Abstractions` rule.
