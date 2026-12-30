# ADR 0026: Recurring commands use a table and no scheduler library

Status: accepted

## Context

"Every night at two" is needed in most applications that have an outbox. With several servers, a timer in each process does the work several times. Scheduler libraries solve it, with their own tables, their own way to run code, and a second dependency.

## Decision

- A recurring command is an ordinary command and goes through all behaviors. The only new thing is who sends it.
- One row for each command in the table `RecurringCommands`. A worker takes a due row with a lease and extends it while the command runs. If the server dies, another one takes over after a minute.
- The end of a run is written **in the transaction of the command**. So after a crash the run either happened completely, or happens again.
- **Missed runs count once.** After a weekend without a server, the nightly job runs one time and not three. `SkipAfter` leaves a late run out.
- A failed run is repeated 3 times with growing pauses, then the schedule goes on. An error is logged. A run never overlaps with the next one of the same command.
- The schedule in the code wins over the one in the table. A server that starts with another one writes it into the row, and running servers with the old one stop running the command. If an old server restarts during a rolling update and puts its schedule back, the new ones wait 10 minutes before they correct it, so that two versions do not move the row back and forth.
- The cron parser is our own: five fields, names, ranges, steps, `@daily` and the like. When the clock changes, a time that does not exist runs later by that difference, and a time that exists twice runs once.
- The table has its own method `AddRecurringCommandTable`, so applications without recurring commands need no migration.

**Rejected:** delayed outbox messages that store the next one, because one lost message would end the schedule for good; seconds in the schedule, which would need far more polling; jobs created at run time by users, which is the work of a scheduler.

## Consequences

- A command starts up to 10 seconds after its time.
- What a command does outside of the database can happen twice after a crash, as with the outbox.
