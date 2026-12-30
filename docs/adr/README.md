# Architecture decision records

Each record says what was decided, why, and what was measured or left unverified. A decision changes only through a new record.

| ADR | Decision |
|---|---|
| [0001](0001-modules-and-manifest.md) | One generated module class for each project, with an assembly manifest |
| [0002](0002-closing-open-behaviors.md) | Open generic behaviors are closed by generic virtual methods |
| [0003](0003-pipeline-chain.md) | Pipeline of linked nodes with a 16-byte `next` value |
| [0004](0004-send-routing.md) | Table routing for each provider; interceptors in optimized builds |
| [0005](0005-lifetimes-and-isolation.md) | Scoped handlers, transient behaviors and mediator, no provider state in statics |
| [0006](0006-notifications.md) | Notification strategies, behaviors and exact type matching |
| [0007](0007-failure-contract.md) | Failure contract without a `Result` type of our own |
| [0008](0008-dependencies-and-licenses.md) | Dependency floors, Roslyn version and license policy |
| [0009](0009-diagnostics-in-an-analyzer.md) | Diagnostics come from a separate analyzer |
| [0010](0010-telemetry.md) | Traces and metrics in the core, never message content |
| [0011](0011-message-map.md) | Message map written by the build |
| [0012](0012-testing-and-templates.md) | Test package without dependencies, item templates |
| [0013](0013-policies-as-attributes.md) | Policies are attributes on messages, checked against the added behaviors at build time |
| [0014](0014-caching-and-resilience.md) | How caching, retries and the circuit breaker stay correct |
| [0015](0015-problem-details.md) | Failures as ProblemDetails |
| [0016](0016-transactions-and-domain-events.md) | One transaction for each command, and event types that say when |
| [0017](0017-outbox-and-inbox.md) | Outbox with leases, inbox for each handler, at least once |
| [0018](0018-idempotency.md) | Idempotency keys in the transaction of the command |
| [0019](0019-migration-tool.md) | The MediatR migration tool reads syntax only and shows before it writes |
| [0020](0020-outbox-operations.md) | Delayed messages, numbers and delivery on demand without new tables or dependencies |
| [0021](0021-http-user.md) | The user and the permissions of a web request |
| [0022](0022-cache-and-commit.md) | Cached responses end after the commit and on all servers |
| [0023](0023-outbox-user-and-order.md) | The user and the order of outbox messages |
| [0024](0024-generic-handlers.md) | Generic handlers are closed at compile time |
| [0025](0025-stored-messages.md) | The form of stored messages is a file in the repository |
| [0026](0026-recurring-commands.md) | Recurring commands use a table and no scheduler library |
| [0027](0027-audit-table.md) | The audit table is written after the command, on its own |
| [0028](0028-ai-tools.md) | Queries as tools for AI models |
| [0029](0029-compatibility.md) | What stays the same within 1.x |
