# ADR 0023: The user and the order of outbox messages

Status: accepted. Extends ADR 0017.

## The user

- The outbox stores `UserId` and `GroupId`. **No permissions**: they may be withdrawn before the delivery, and a stored copy would be a way around that.
- `IRestorableRequestUser` has a method `Restore`, and the worker calls it at the start of the scope, before the `DbContext` is created, because a tenant filter may read the group there. Replacing the `IRequestUser` of the application in the container was rejected: it depends on the order of registrations.
- An `IRequestUser` that cannot be restored is logged once as information.
- A context from a pool was created with the root provider. No scoped service may come from there, so outside of a command such a message has no user.

## The order

- The key is a property of the message (`IOrderedMessage`), as with `IIdempotent`. The order is guaranteed among the messages of one outbox with one key.
- **The place comes from a sequence of the database**, fetched right before the save. Rejected: the time (clocks differ between servers), the identifier (version 7 is random within a millisecond, and SQL Server sorts it differently), and an identity column (the database does not promise in which order the rows of one statement get their numbers). One number covers up to 65,536 messages of a save, so a save with ordered messages costs one more round trip, and others none.
- A message is due only when no message before it is undelivered. This is part of the statement that locks due messages, so it needs no further lock and holds over all servers. An index on key, delivery and place answers it.
- On SQL Server this look at earlier messages uses `READUNCOMMITTED`. `READPAST` would overlook a message that another worker is taking, and a shared lock would stop the worker for as long as a command with this key is running.
- **A message that was given up still holds back the later ones.** Going on would make the order wrong for good, and reviving the old message later would even apply an old state over a new one. An operator decides: retry or delete.
- A scheduled message cannot have a key. It would hold back all others until its time.

## Limits

- Commands that run at the same time have no order between them.
- Many messages behind one that is stuck are looked at again with each poll.
- The table gets four columns, an index and a sequence, so the application needs a migration.
