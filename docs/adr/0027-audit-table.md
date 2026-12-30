# ADR 0027: The audit table is written after the command, on its own

Status: accepted

## Context

`AuditBehavior` left the storage to the application, and nearly everybody writes the same table.

## Decision

- `AddAuditWriter<TContext>()` and `modelBuilder.AddAuditTable()` in the EF Core package. It works with every relational provider.
- Each entry is saved with a context of its own, after the command. Refused and failed commands, whose transaction is taken back, are recorded too.
- `IAuditWriter`, `AuditEntry` and `AuditOutcome` moved to `VeloMediator.Abstractions`, so that the EF Core package does not need FluentValidation and Polly. Namespace and compiled programs stay as they are.
- Nothing is deleted by default. `KeepAudit` sets a limit. How long entries must be kept is a legal question that a library cannot answer.
- The table stores the command, the user, the group, the time, the duration, the outcome, the code of the failure and the trace. Never the content.

**Rejected:** writing the entry in the transaction of the command. It would record exactly the successful commands, and refused attempts are the interesting ones.

## Consequences

A process that dies between the commit and the entry leaves none. An application that must prove every change needs the history in its own transaction, for example with a domain event.
