# ADR 0025: The form of stored messages is a file in the repository

Status: accepted

## Context

An outbox message is JSON that an older version has written. Renaming a property compiles, passes the tests, and fails in production with the messages of yesterday, or loses a value without a sign.

## Decision

- `stored-messages.txt` beside a project holds the form of its outbox messages as System.Text.Json reads them. The analyzer compares: VMED038 for a change that old messages cannot follow, VMED039 for a harmless one that is not recorded, VMED040 for a name that is gone.
- The project opts in by having the file. `dotnet build -p:VeloMediatorUpdateStoredMessages=true` writes it.
- Updating records only what is safe. A breaking change keeps its old lines, so the command cannot be used to silence VMED038. Accepting one means deleting lines by hand, which a review sees.
- A renamed property is reported even where both are optional, because the old value would be lost.
- A project with messages but without the analyzer, such as a contracts project, is checked in the project that handles them.

**Rejected:** comparing with the last release, which needs the network or a package; a check at the start of the application, which is too late; tests that the user writes, which nobody writes for the message that breaks.

## Not detected

- Custom converters: the type is recorded, but not what the converter writes. Settings in `MediatorDatabaseOptions.Json` are not known to the compiler either.
- A new meaning of the same property, such as another unit.
- Stored responses of idempotent commands. They live for a day by default.
- Whether messages with the old form still exist. The file says what may be there.
