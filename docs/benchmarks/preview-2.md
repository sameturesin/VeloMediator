# Measurements for 1.0.0-preview.2

Measured on 2026-12-28 with the code of `1.0.0-preview.2`, on a shared 4-core cloud machine (Intel Xeon 2.30 GHz, Ubuntu 24.04, .NET 10.0.16). It replaces the [measurements of Stage 3](stage-3.md), which found three cases in which we were slower than Mediator, and adds the packages Behaviors, AspNetCore and EntityFrameworkCore.

In short:

- **Through `ISender` and `IPublisher`, no scenario is slower than with Mediator any more**, as long as the compiler knows the type of the message.
- A scoped request takes 31 to 40 % less time than with Mediator and 43 to 59 % less than with MediatR, with less memory than both.
- An application with 10 messages starts about 1 ms earlier than with Mediator, one with 500 messages about 15 ms earlier.
- A ready-made behavior costs at most 0.21 µs more than the same work written by hand. `ToHttpResult` costs no measurable time.
- `TransactionBehavior` costs no measurable time over a transaction by hand. An outbox message adds about 0.1 ms to a command over a self-written message row.

## The core, compared with other libraries

"Time" is the time against Mediator 3.0.2, called through its interface. 0.69 means 31 % less. The target is at most 1.10.

| Target | Type known to the compiler | Type unknown |
|---|---|---|
| Singleton, synchronous: 0 B | **Met** | **Met** |
| Scoped request: not more memory than Mediator, clearly less than MediatR | **Met**: 368 / 440 / 512 B, Mediator 440 / 848 / 1232 B, MediatR 544 / 1072 / 1504 B with 0 / 3 / 6 behaviors | the same |
| Scoped notification, 1 / 5 handlers | **Met**: 368 / 824 B, Mediator 792 / 1720 B, MediatR 632 / 1240 B | the same |
| Time, scoped request with 0 / 3 / 6 behaviors | **Met**: 0.69 / 0.62 / 0.60 | not measured |
| Time, scoped notification with 1 / 5 handlers | **Met**: 0.36 / 0.41 | not measured |
| Time, really asynchronous handler | **Met**: 0.99 | not measured |
| Time, singleton with 0 / 3 / 6 behaviors | **Met**: 0.45 / 0.61 / 0.56 | 0 behaviors **missed**: 1.46, about 3 ns. 3 / 6 **met**: 0.95 / 0.78 |
| Time, singleton with 500 messages | **Met**: 0.34 | **Met**: 0.79 |
| Time, singleton notification with 1 / 5 handlers | **Met**: 0.43 / 0.40 | **Met**: 1.01 / 0.45 |

What is still faster than we are:

- **Mediator's own class instead of its interface.** Mediator generates a class with one method for each message. A singleton without behaviors takes 1.2 ns through it and 2.7 ns with us. With 3 and 6 behaviors we are ahead. We have no such class, because it would have to know all messages of all projects of an application.
- **A message whose type the compiler does not know**, such as a variable of the type `IRequest<T>`: a singleton without behaviors takes 8.7 ns, with Mediator 6.0 ns.

### What changed since 1.0.0-preview.1

- Interceptors are on in optimized builds. Before, a project had to ask for them ([ADR 0004](../adr/0004-send-routing.md)).
- The table of messages has no two messages in one place, and the first four handlers of a notification have call sites of their own.
- The start compiles fewer small methods, and the diagnostics library of .NET is loaded in the background while the application registers its services. With a single processor core that second part gains nothing.

### How the numbers are made

One process runs all libraries in turns of roughly a millisecond, 300 rounds, and rotates who goes first, because the speed of a shared machine changes within minutes. The table shows the median over 9 processes. "Time against Mediator" is computed within each process before taking the median, so it can differ a little from the quotient of the two medians. All libraries get the same handler, the same behaviors that do nothing, and the same lifetimes. In our rows the interceptors come from the normal build settings of the package. In Mediator's favor, the measured message is the first one that its generated code tests for. [More about the method](stage-3.md#how-the-numbers-are-made)

| Scenario | Behaviors | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |
|---|---:|---|---:|---:|---:|---:|---:|
| singleton | 0 | Direct | 0.8 | 0.8 to 0.8 | 0.3 | 0.13 | 0 B |
| singleton | 0 | VeloMediator | 2.7 | 2.5 to 3.3 | 2.1 | 0.45 | 0 B |
| singleton | 0 | VeloMediator (type unknown) | 8.7 | 7.8 to 9.0 | 7.9 | 1.46 | 0 B |
| singleton | 0 | Mediator 3.0.2 | 6.0 | 5.7 to 11.1 | 5.6 | 1.00 | 0 B |
| singleton | 0 | Mediator 3.0.2 (concrete class) | 1.2 | 1.1 to 1.3 | 0.8 | 0.20 | 0 B |
| singleton | 0 | MediatR 12.5.0 | 69.1 | 67.9 to 72.3 | 65.8 | 11.65 | 200 B |
| singleton | 3 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.02 | 0 B |
| singleton | 3 | VeloMediator | 8.1 | 8.0 to 9.5 | 8.1 | 0.61 | 0 B |
| singleton | 3 | VeloMediator (type unknown) | 12.9 | 12.6 to 14.2 | 12.7 | 0.95 | 0 B |
| singleton | 3 | Mediator 3.0.2 | 13.3 | 12.3 to 14.6 | 13.2 | 1.00 | 0 B |
| singleton | 3 | Mediator 3.0.2 (concrete class) | 8.7 | 7.7 to 10.1 | 8.7 | 0.66 | 0 B |
| singleton | 3 | MediatR 12.5.0 | 215.2 | 213.0 to 222.6 | 212.5 | 16.09 | 608 B |
| singleton | 6 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.01 | 0 B |
| singleton | 6 | VeloMediator | 13.5 | 13.4 to 15.0 | 13.4 | 0.56 | 0 B |
| singleton | 6 | VeloMediator (type unknown) | 18.8 | 18.5 to 20.4 | 18.5 | 0.78 | 0 B |
| singleton | 6 | Mediator 3.0.2 | 23.7 | 22.8 to 24.9 | 23.3 | 1.00 | 0 B |
| singleton | 6 | Mediator 3.0.2 (concrete class) | 18.3 | 16.9 to 19.5 | 18.1 | 0.77 | 0 B |
| singleton | 6 | MediatR 12.5.0 | 315.6 | 312.1 to 391.0 | 311.1 | 13.32 | 944 B |
| singleton 500 messages | 0 | VeloMediator | 3.9 | 3.6 to 3.9 | 3.6 | 0.34 | 0 B |
| singleton 500 messages | 0 | VeloMediator (type unknown) | 9.2 | 8.5 to 14.4 | 8.8 | 0.79 | 0 B |
| singleton 500 messages | 0 | Mediator 3.0.2 | 11.6 | 11.1 to 14.7 | 11.1 | 1.00 | 0 B |
| singleton 500 messages | 0 | MediatR 12.5.0 | 93.0 | 90.5 to 95.4 | 91.2 | 7.84 | 264 B |
| async singleton | 3 | Direct | 783.0 | 724.1 to 809.3 | 610.6 | 0.94 | 104 B |
| async singleton | 3 | VeloMediator | 825.7 | 790.3 to 847.9 | 695.6 | 0.99 | 104 B |
| async singleton | 3 | Mediator 3.0.2 | 832.6 | 806.4 to 862.3 | 726.2 | 1.00 | 104 B |
| async singleton | 3 | MediatR 12.5.0 | 953.1 | 911.7 to 978.8 | 895.5 | 1.12 | 696 B |
| publish to listeners (singleton) | 1 | VeloMediator | 2.8 | 2.8 to 2.8 | 2.6 | 0.43 | 0 B |
| publish to listeners (singleton) | 1 | VeloMediator (type unknown) | 6.7 | 6.6 to 6.7 | 6.2 | 1.01 | 0 B |
| publish to listeners (singleton) | 1 | Mediator 3.0.2 | 6.6 | 6.4 to 6.7 | 6.4 | 1.00 | 0 B |
| publish to listeners (singleton) | 1 | MediatR 12.5.0 | 104.6 | 99.9 to 112.6 | 101.1 | 16.12 | 288 B |
| publish to listeners (singleton) | 5 | VeloMediator | 14.4 | 14.1 to 20.3 | 14.4 | 0.40 | 0 B |
| publish to listeners (singleton) | 5 | VeloMediator (type unknown) | 15.9 | 15.4 to 21.4 | 14.5 | 0.45 | 0 B |
| publish to listeners (singleton) | 5 | Mediator 3.0.2 | 35.7 | 34.4 to 42.0 | 35.4 | 1.00 | 0 B |
| publish to listeners (singleton) | 5 | MediatR 12.5.0 | 306.6 | 291.3 to 349.3 | 291.5 | 8.80 | 896 B |
| publish to listeners (scoped) | 1 | VeloMediator | 151.3 | 138.2 to 163.4 | 134.0 | 0.36 | 368 B |
| publish to listeners (scoped) | 1 | Mediator 3.0.2 | 427.4 | 398.4 to 448.9 | 388.9 | 1.00 | 792 B |
| publish to listeners (scoped) | 1 | MediatR 12.5.0 | 280.3 | 267.4 to 307.9 | 256.8 | 0.67 | 632 B |
| publish to listeners (scoped) | 5 | VeloMediator | 420.8 | 412.3 to 448.9 | 402.1 | 0.41 | 824 B |
| publish to listeners (scoped) | 5 | Mediator 3.0.2 | 1020.9 | 959.4 to 1048.3 | 941.8 | 1.00 | 1720 B |
| publish to listeners (scoped) | 5 | MediatR 12.5.0 | 496.0 | 473.6 to 544.0 | 457.9 | 0.49 | 1240 B |
| scoped | 0 | Direct | 116.8 | 102.0 to 126.8 | 100.8 | 0.55 | 336 B |
| scoped | 0 | VeloMediator | 139.8 | 131.1 to 154.7 | 130.2 | 0.69 | 368 B |
| scoped | 0 | VeloMediator (scoped behaviors) | 144.1 | 131.2 to 159.4 | 129.8 | 0.70 | 368 B |
| scoped | 0 | Mediator 3.0.2 (transient behaviors) | 205.8 | 188.0 to 219.2 | 184.5 | 1.00 | 440 B |
| scoped | 0 | Mediator 3.0.2 (scoped behaviors) | 209.5 | 188.7 to 218.2 | 184.9 | 1.02 | 440 B |
| scoped | 0 | MediatR 12.5.0 | 244.2 | 234.8 to 262.1 | 218.8 | 1.19 | 544 B |
| scoped | 3 | Direct | 107.4 | 104.1 to 119.0 | 100.5 | 0.36 | 336 B |
| scoped | 3 | VeloMediator | 191.2 | 188.1 to 193.8 | 174.8 | 0.62 | 440 B |
| scoped | 3 | VeloMediator (scoped behaviors) | 362.1 | 350.9 to 368.1 | 339.1 | 1.18 | 800 B |
| scoped | 3 | Mediator 3.0.2 (transient behaviors) | 305.6 | 291.6 to 328.9 | 282.6 | 1.00 | 848 B |
| scoped | 3 | Mediator 3.0.2 (scoped behaviors) | 532.4 | 516.5 to 554.0 | 513.5 | 1.76 | 1208 B |
| scoped | 3 | MediatR 12.5.0 | 471.8 | 441.4 to 491.6 | 421.9 | 1.54 | 1072 B |
| scoped | 6 | Direct | 103.7 | 102.2 to 105.3 | 100.7 | 0.26 | 336 B |
| scoped | 6 | VeloMediator | 230.1 | 224.1 to 241.9 | 220.8 | 0.60 | 512 B |
| scoped | 6 | VeloMediator (scoped behaviors) | 494.9 | 482.6 to 501.8 | 483.4 | 1.25 | 872 B |
| scoped | 6 | Mediator 3.0.2 (transient behaviors) | 391.1 | 383.8 to 423.1 | 371.2 | 1.00 | 1232 B |
| scoped | 6 | Mediator 3.0.2 (scoped behaviors) | 859.5 | 846.1 to 879.7 | 835.5 | 2.20 | 2392 B |
| scoped | 6 | MediatR 12.5.0 | 548.1 | 537.6 to 556.4 | 537.2 | 1.39 | 1504 B |

A singleton "Direct" call is so cheap that the compiler removes most of it. Read it as "almost nothing".

## Start

A new process registers everything, builds the container, creates a scope and sends the first request, with three behaviors. Median of 31 processes for each row, started in turns. "Host" means that the diagnostics library of .NET is loaded before the clock starts, as in every ASP.NET Core application.

| Application | Messages | Library | Median ms | Range |
|---|---:|---|---:|---:|
| console | 10 | VeloMediator | 14.4 | 13.8 to 16.0 |
| console | 10 | Mediator 3.0.2 | 15.2 | 14.7 to 16.6 |
| console | 10 | MediatR 12.5.0 | 18.0 | 17.3 to 18.9 |
| console | 500 | VeloMediator | 49.9 | 48.1 to 52.5 |
| console | 500 | Mediator 3.0.2 | 65.3 | 62.3 to 69.0 |
| console | 500 | MediatR 12.5.0 | 65.3 | 64.0 to 69.6 |
| host | 10 | VeloMediator | 13.7 | 13.3 to 14.7 |
| host | 10 | Mediator 3.0.2 | 15.2 | 14.7 to 16.3 |
| host | 10 | MediatR 12.5.0 | 17.9 | 17.5 to 18.6 |
| host | 500 | VeloMediator | 49.2 | 47.3 to 52.3 |
| host | 500 | Mediator 3.0.2 | 65.5 | 62.6 to 68.6 |
| host | 500 | MediatR 12.5.0 | 65.5 | 63.8 to 67.1 |

## Ready-made behaviors

These numbers do not compare libraries. They answer "what do I pay for the package instead of writing it myself?" Each scenario sends one scoped request whose handler returns at once: without a behavior, with the same work written around the call, and with the behavior. The log formats its text and throws it away, and the audit writer and the permission check do nothing, so only the overhead is left. Median of 5 processes, 300 rounds each, in turns like above.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Logging | No behavior | 137 ns | 132 ns to 140 ns |  | 400 B |
| Logging | By hand | 383 ns | 378 ns to 390 ns | 246 ns | 496 B |
| Logging | VeloMediator.Behaviors | 380 ns | 372 ns to 389 ns | 242 ns | 528 B |
| Audit | No behavior | 137 ns | 132 ns to 139 ns |  | 400 B |
| Audit | By hand | 301 ns | 300 ns to 303 ns | 164 ns | 512 B |
| Audit | VeloMediator.Behaviors | 351 ns | 349 ns to 353 ns | 213 ns | 624 B |
| Validation | No behavior | 145 ns | 141 ns to 146 ns |  | 400 B |
| Validation | By hand | 1124 ns | 1114 ns to 1213 ns | 981 ns | 3512 B |
| Validation | VeloMediator.Behaviors | 1330 ns | 1292 ns to 1488 ns | 1185 ns | 3600 B |
| Authorization | No behavior | 143 ns | 141 ns to 155 ns |  | 400 B |
| Authorization | By hand | 195 ns | 188 ns to 205 ns | 51 ns | 424 B |
| Authorization | VeloMediator.Behaviors | 252 ns | 236 ns to 265 ns | 107 ns | 448 B |
| Caching, response found | No behavior | 146 ns | 142 ns to 149 ns |  | 400 B |
| Caching, response found | By hand | 137 ns | 134 ns to 145 ns | -9 ns | 168 B |
| Caching, response found | VeloMediator.Behaviors | 311 ns | 310 ns to 323 ns | 168 ns | 592 B |
| Timeout and retries, query | No behavior | 153 ns | 141 ns to 158 ns |  | 400 B |
| Timeout and retries, query | By hand | 517 ns | 490 ns to 537 ns | 364 ns | 400 B |
| Timeout and retries, query | VeloMediator.Behaviors | 584 ns | 545 ns to 597 ns | 426 ns | 488 B |
| All six, command | No behavior | 146 ns | 145 ns to 151 ns |  | 400 B |
| All six, command | VeloMediator.Behaviors | 3127 ns | 3088 ns to 3243 ns | 2982 ns | 4496 B |
| All six, query found in the cache | No behavior | 148 ns | 145 ns to 152 ns |  | 400 B |
| All six, query found in the cache | VeloMediator.Behaviors | 796 ns | 760 ns to 831 ns | 648 ns | 800 B |

- Validation is mostly FluentValidation, and "timeout and retries" is mostly Polly. The caller pays for them by hand as well.
- Validation and caching differ most from code by hand, by about 0.2 µs. The caching behavior builds a key that keeps message types and users apart, and lets a caller give up without stopping the handler for the others. The code by hand does neither. It never reaches the handler, which is why it can be as fast as no behavior at all.
- All six together cost more than the sum of the single rows. The reason was not examined.

## HTTP responses

`ToHttpResult` against `TypedResults` by hand, writing the response into memory, without a network. Both write the same body. Median of 5 processes.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Success (200) | By hand | 732 ns | 727 ns to 754 ns |  | 1880 B |
| Success (200) | VeloMediator.AspNetCore | 738 ns | 730 ns to 749 ns | 2 ns | 1880 B |
| Failure (404, ProblemDetails) | By hand | 1484 ns | 1475 ns to 1623 ns |  | 2920 B |
| Failure (404, ProblemDetails) | VeloMediator.AspNetCore | 1368 ns | 1346 ns to 1507 ns | -128 ns | 2648 B |

## Commands with a database

One command writes one new row through EF Core 10. PostgreSQL 17 and SQL Server 2022 run in containers on the same machine, with their default settings. Median of 5 processes.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| PostgreSQL | By hand: SaveChanges only | 0.52 ms | 0.50 ms to 0.52 ms |  | 75343 B |
| PostgreSQL | By hand: transaction | 0.95 ms | 0.87 ms to 0.96 ms | 0.42 ms | 79135 B |
| PostgreSQL | TransactionBehavior | 0.94 ms | 0.88 ms to 0.95 ms | 0.42 ms | 80064 B |
| PostgreSQL | By hand: transaction and a row for a message | 0.99 ms | 0.93 ms to 1.00 ms | 0.47 ms | 86600 B |
| PostgreSQL | TransactionBehavior and outbox message | 1.07 ms | 1.04 ms to 1.09 ms | 0.55 ms | 96325 B |
| PostgreSQL | TransactionBehavior and IdempotencyBehavior | 1.60 ms | 1.53 ms to 1.62 ms | 1.07 ms | 98990 B |
| SQL Server | By hand: SaveChanges only | 0.99 ms | 0.96 ms to 1.04 ms |  | 114051 B |
| SQL Server | By hand: transaction | 1.80 ms | 1.73 ms to 1.87 ms | 0.81 ms | 118860 B |
| SQL Server | TransactionBehavior | 1.76 ms | 1.72 ms to 1.85 ms | 0.77 ms | 119598 B |
| SQL Server | By hand: transaction and a row for a message | 1.80 ms | 1.75 ms to 1.87 ms | 0.81 ms | 125268 B |
| SQL Server | TransactionBehavior and outbox message | 1.89 ms | 1.85 ms to 2.00 ms | 0.90 ms | 134544 B |
| SQL Server | TransactionBehavior and IdempotencyBehavior | 2.62 ms | 2.56 ms to 2.78 ms | 1.64 ms | 144662 B |

- `TransactionBehavior` and a transaction by hand take the same time. The transaction itself is what costs, against `SaveChanges` alone.
- The outbox message is written in the same `SaveChanges` as the row. "By hand" writes a plain row in its place, without headers or a trace.
- Idempotency costs the most, because it stores the key and the response in the same transaction, with round trips of their own.

### Outbox delivery

2,000 waiting messages with a handler that returns at once, for the throughput. For the delay, one message at a time in an idle application. One application instance, median of 5 processes.

| Database | Measure | Median | Range |
|---|---|---:|---:|
| PostgreSQL | Messages per second, parallelism 4 | 676/s | 588/s to 682/s |
| PostgreSQL | Messages per second, parallelism 16 | 1707/s | 1657/s to 1767/s |
| PostgreSQL | Commit to handler, median | 2.54 ms | 2.47 ms to 3.18 ms |
| PostgreSQL | Commit to handler, 95th percentile | 3.55 ms | 3.00 ms to 4.66 ms |
| SQL Server | Messages per second, parallelism 4 | 437/s | 427/s to 448/s |
| SQL Server | Messages per second, parallelism 16 | 960/s | 831/s to 974/s |
| SQL Server | Commit to handler, median | 4.85 ms | 4.36 ms to 5.09 ms |
| SQL Server | Commit to handler, 95th percentile | 5.95 ms | 5.78 ms to 7.10 ms |

`Parallelism` is an option of the outbox. The throughput depends on the disk and the CPU of the database server, so measure on your own.

## Read them with care

- The machine is shared, and the databases ran on the same 4 cores as the application. The database numbers are good for comparing rows with each other and not for planning capacity.
- Allocated bytes are exact in the parts without a database.
- Not measured: the add-on packages against other libraries, several application instances, a database over a network, long runs under load, and .NET 11.

## Repeat it

```shell
cd benchmarks
./run-interleaved.sh 9
./run-cold.sh 31
export VELOMEDIATOR_TEST_POSTGRESQL="Host=...;Username=...;Password=..."      # without a database
export VELOMEDIATOR_TEST_SQLSERVER="Server=...;User Id=...;Password=..."
./run-addons.sh 5
python3 chart.py <saved table of run-interleaved.sh>
```
