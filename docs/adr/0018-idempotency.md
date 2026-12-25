# ADR 0018: Idempotent commands

Status: accepted, implemented in Stage 5

## Decision

- The key is a property of the command (`IIdempotent`), not something that is read from HTTP. So it works for commands from a queue too, and the analyzer can report a missing behavior (VMED035).
- The key is inserted **before** the handler, in the transaction of the command. A second request waits on it in the database, and therefore also across servers.
- PostgreSQL makes a transaction unusable after a violated key, so the statement is `INSERT ... ON CONFLICT DO NOTHING`. SQL Server keeps the transaction, so the violation is caught there. `WHERE NOT EXISTS` with a range lock would have stopped commands with other keys.
- The primary key is a SHA-256 hash of user, command name and key, each with its length in front. A fixed length suits an index, and the comparison does not depend on the collation: SQL Server would treat `KEY` and `key` as equal.
- The content is stored as a hash. The response is stored as JSON, because a repetition needs it.
- A failure is not stored. Otherwise a user could never repeat a command that failed for a reason that has passed.
- The first call checks that the response can be read back from JSON. A type that loses its content would otherwise return an empty answer for each repetition.
- Without an `IRequestUser` it does not run. Users who are not signed in share one space; the guide says so.

## Checked

On both servers: 12 simultaneous requests from two applications with one key ran the handler once; other keys did not wait; other content, other users, failures and exceptions.
