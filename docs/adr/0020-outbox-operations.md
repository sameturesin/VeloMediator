# ADR 0020: Operating the outbox

Status: accepted. Continues ADR 0017

## Decision

- **A message for later uses the column `DueAt`**, which the retries already need. So there is no migration and no second table. The time is converted to UTC, because PostgreSQL accepts no other offset. The database decides when the time has come; the clock of the application only computes the time.
- `AddToOutbox` with a time returns the identifier. The older method without a time returns nothing and stays so, because a change would break compiled programs.
- An entity cannot choose a time for its events. A handler of a domain event can, in the same transaction, so a second kind of message is not needed.
- **Canceling deletes the row**, but only without a lease. The statement waits for the lock of a worker that is claiming the row, and then sees the lease. It is part of the transaction of the caller.
- `OutboxStatus` comes from one statement, so no message is counted twice.
- **No health check class.** It would add a dependency for three lines of code that every application writes differently. The guide shows them.
- The metrics come from the worker, every 15 seconds, and only if somebody listens. Asking the database inside the callback of a gauge would block the exporter. The meter belongs to the worker and is not static, because it holds numbers of a provider (ADR 0005). It runs beside the deliveries, so that it still reports when all of them hang. When the database is away, nothing is reported.
- **Delivery on demand is part of this package and not of `VeloMediator.Testing`**, which has no dependency on EF Core (ADR 0012). It uses the code of the worker, so a test sees leases, inbox and transactions as they are. It waits for messages that a running worker has leased, and it throws what the handlers throw.
- With `until`, the messages that are scheduled when the call begins become due. Those that a handler schedules during the call wait for the next call, because a message that schedules itself again would never end. The pause after an error stays, otherwise a broken handler would be repeated until it is given up.

## Checked

On both servers, except the metrics and the cancellation of a delivery on demand, which were tested on PostgreSQL only.

## Not done

Repeated work, such as every night. It needs a table of schedules and a rule for the time in which no server ran.
