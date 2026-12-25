# ADR 0016: Transactions and domain events

Status: accepted, implemented in Stage 5

## Decision

- `TransactionBehavior` always calls `SaveChanges` after a success. Two rules ("save yourself" or "do not") would depend on the behaviors of the application, which a handler cannot see.
- The whole pipeline after the behavior runs inside the execution strategy. The change tracker is cleared whenever the transaction was not committed, so neither a retry nor the next command in the scope saves changes that the database has forgotten.
- **Commit with an unknown outcome.** EF Core would repeat the whole block when the connection is lost during the commit, which could do the work twice. Such an error is wrapped in `CommitOutcomeUnknownException`, which no strategy calls transient. The errors that say for certain that nothing was saved (SQLSTATE class 40 and 23) are passed on and may be retried. `verifySucceeded` of EF Core was not used: it needs a question that only the application can ask.
- A command inside a command joins its transaction. An ignored failure of the inner one is an exception, because half of the work would be saved otherwise. Savepoints were not used: they would make "one command, one transaction" untrue.
- **The event type says when.** `IDomainEvent` runs inside the transaction, `IOutboxMessage` after the commit. Any other notification in `DomainEvents`, or one that is both, is an exception.
- `IDomainEvent` outside of a command is an exception. Its handlers could not be taken back.
- An interceptor of EF Core reads the events, so the application keeps its own `DbContext` base class. It is added with `ConfigureDbContext`, which also works for pooled contexts.

## Checked

On SQL Server 2022 and PostgreSQL 17: a killed session in the middle of a handler and during the commit, a real deadlock between two commands, failures, exceptions, nested commands, cancellation, a pooled context after a failure. SQL Server reports a killed session with error number 0, which `EnableRetryOnFailure` does not call transient unless the application adds that number.
