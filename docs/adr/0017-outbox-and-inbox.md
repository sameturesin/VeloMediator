# ADR 0017: Outbox and inbox

Status: accepted, implemented in Stage 5

## Decision

- **Claim, lease, deliver.** A short transaction locks due rows, skips those that others have locked, and writes a lease. No lock is held while a handler runs. All times come from the clock of the database, because the clocks of servers differ.
- Handlers are canceled after 90 % of the lease. Each result is written only if the lease is still the same.
- **The inbox entry is written before the handler, in the transaction of the handler.** The second worker waits on the key until the first one has finished, and then does nothing. That covers even a handler that ignored its cancellation.
- Each handler has a scope and a transaction of its own. One transaction for all would repeat the successful ones after a failure of another. `[NotificationStrategy]` therefore has no meaning for the outbox.
- **At least once.** "Exactly once" holds only for changes in the database of the handler, and the guide says so in these words.
- Names come from `[MessageName]` and are looked up in a table of types that have a handler in this application. No type is ever loaded by name (CWE-502). An unknown name is retried and not given up at once, because during a rolling update an older server meets messages of a newer one.
- Two names that are equal, or a missing name, stop the application when it starts. The analyzer reports a missing name earlier (VMED033).
- Only the type names of exceptions are stored. The log gets the exception itself, as in ADR 0006.
- Raw SQL is used for two kinds of statement only: lock and skip, and insert unless it exists. The names of tables and columns come from the model.
- The outbox works with any `SaveChanges`, not only inside of commands.

## Checked

On both servers: a process that is killed before the commit, after the commit and during a delivery; two workers with 150 messages; the end of a lease; growing pauses; giving up and reviving; shutdown with and without patience; cleaning; a database that is not there at first. The tests found one error: after an impatient shutdown a message stayed leased until the end of the lease. It is now returned at once.

## Not done

No order between messages, no message groups, no notification from the database (`LISTEN`). Polling every 2 seconds finds messages of other servers; those of the same process are found at once.
