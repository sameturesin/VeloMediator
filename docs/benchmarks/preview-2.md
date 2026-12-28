# Measurements before 1.0.0-preview.2

Measured on 2026-12-28 with the code of the main branch after `1.0.0-preview.1`, on a shared 4-core cloud machine (Intel Xeon 2.10 GHz, Ubuntu 24.04, .NET 10.0.16). It repeats the [measurements of Stage 3](stage-3.md) and adds the packages that had none: Behaviors, AspNetCore and EntityFrameworkCore.

In short:

- **The core is as fast as in Stage 3**, with the same memory to the byte.
- A scoped request takes 28 to 36 % less time than with Mediator and 42 to 57 % less than with MediatR.
- A ready-made behavior costs 0.02 to 0.26 µs more than the same work written by hand. `ToHttpResult` costs no measurable time.
- `TransactionBehavior` costs no measurable time over a transaction by hand. An outbox message adds 0.10 to 0.13 ms to a command over a self-written message row.

## The core, compared with other libraries

"Time" is the time against Mediator 3.0.2. 0.72 means 28 % less, 1.15 means 15 % more. The target is at most 1.10.

| Target | Default | With interceptors |
|---|---|---|
| Singleton, synchronous: 0 B | **Met** | **Met** |
| Scoped request: not more memory than Mediator, clearly less than MediatR | **Met**: 368 / 440 / 512 B, Mediator 440 / 848 / 1232 B, MediatR 544 / 1072 / 1504 B with 0 / 3 / 6 behaviors | the same |
| Scoped notification, 1 / 5 handlers | **Met**: 368 / 824 B, Mediator 792 / 1720 B, MediatR 632 / 1240 B | the same |
| Time, scoped request with 0 / 3 / 6 behaviors | **Met**: 0.72 / 0.66 / 0.64 | not measured |
| Time, scoped notification with 1 / 5 handlers | **Met**: 0.38 / 0.45 | not measured |
| Time, really asynchronous handler | **Met**: 1.00 | not measured |
| Time, singleton with 3 / 6 behaviors | **Met**: 1.08 / 0.86 | **Met**: 0.68 / 0.61 |
| Time, singleton with 500 messages | **Met**: 0.76 | not measured |
| Time, singleton without behaviors | **Missed**: 1.98, about 7 ns | **Met**: 0.75 |
| Time, singleton notification with 1 / 5 handlers | **Missed**: 1.15 / 1.29, about 1 and 12 ns | **Met**: 0.47 / 0.92 |

The singleton without behaviors was at 1.43 in Stage 3. To find out whether the code became slower, the code of Stage 3 ran on this machine too, in turns with today's code, 5 processes each: 11.1 to 14.3 ns then, 10.9 to 12.2 ns now. So the difference comes from the machine and not from a change. At this size, a few instructions decide.

### How the numbers are made

One process runs all libraries in turns of roughly a millisecond, 300 rounds, and rotates who goes first, because the speed of a shared machine changes within minutes. The table shows the median over 9 processes. "Time against Mediator" is computed within each process before taking the median, so it can differ a little from the quotient of the two medians. All libraries get the same handler, the same behaviors that do nothing, and the same lifetimes. [More about the method](stage-3.md#how-the-numbers-are-made)

| Scenario | Behaviors | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |
|---|---:|---|---:|---:|---:|---:|---:|
| singleton | 0 | Direct | 0.5 | 0.3 to 0.9 | 0.3 | 0.05 | 0 B |
| singleton | 0 | VeloMediator | 14.7 | 13.8 to 16.0 | 13.4 | 1.98 | 0 B |
| singleton | 0 | VeloMediator (interceptor) | 5.8 | 5.3 to 9.3 | 4.8 | 0.75 | 0 B |
| singleton | 0 | Mediator 3.0.2 | 7.4 | 7.2 to 14.5 | 6.9 | 1.00 | 0 B |
| singleton | 0 | MediatR 12.5.0 | 86.8 | 82.7 to 104.7 | 83.3 | 11.47 | 200 B |
| singleton | 3 | Direct | 0.3 | 0.3 to 0.4 | 0.3 | 0.02 | 0 B |
| singleton | 3 | VeloMediator | 20.4 | 19.1 to 23.1 | 19.4 | 1.08 | 0 B |
| singleton | 3 | VeloMediator (interceptor) | 12.6 | 12.0 to 15.9 | 11.5 | 0.68 | 0 B |
| singleton | 3 | Mediator 3.0.2 | 18.4 | 16.7 to 23.3 | 17.3 | 1.00 | 0 B |
| singleton | 3 | MediatR 12.5.0 | 268.8 | 263.7 to 290.5 | 259.0 | 14.91 | 608 B |
| singleton | 6 | Direct | 0.3 | 0.3 to 0.4 | 0.3 | 0.01 | 0 B |
| singleton | 6 | VeloMediator | 26.4 | 25.6 to 28.2 | 25.2 | 0.86 | 0 B |
| singleton | 6 | VeloMediator (interceptor) | 18.6 | 18.1 to 20.4 | 17.8 | 0.61 | 0 B |
| singleton | 6 | Mediator 3.0.2 | 31.2 | 29.4 to 31.9 | 28.8 | 1.00 | 0 B |
| singleton | 6 | MediatR 12.5.0 | 387.3 | 378.3 to 401.3 | 375.0 | 12.42 | 944 B |
| singleton 500 messages | 0 | VeloMediator | 13.5 | 12.0 to 15.9 | 12.4 | 0.76 | 0 B |
| singleton 500 messages | 0 | Mediator 3.0.2 | 18.2 | 16.0 to 19.1 | 16.9 | 1.00 | 0 B |
| singleton 500 messages | 0 | MediatR 12.5.0 | 113.7 | 104.9 to 117.3 | 108.4 | 6.25 | 264 B |
| async singleton | 3 | Direct | 958.9 | 915.9 to 1001.6 | 852.8 | 0.94 | 104 B |
| async singleton | 3 | VeloMediator | 1018.3 | 972.9 to 1054.2 | 924.9 | 1.00 | 104 B |
| async singleton | 3 | Mediator 3.0.2 | 1028.2 | 972.0 to 1070.1 | 934.3 | 1.00 | 104 B |
| async singleton | 3 | MediatR 12.5.0 | 1203.1 | 1148.5 to 1242.5 | 1126.5 | 1.18 | 696 B |
| publish to listeners (singleton) | 1 | VeloMediator | 9.2 | 8.9 to 10.0 | 8.8 | 1.15 | 0 B |
| publish to listeners (singleton) | 1 | VeloMediator (interceptor) | 3.7 | 3.6 to 4.5 | 3.6 | 0.47 | 0 B |
| publish to listeners (singleton) | 1 | Mediator 3.0.2 | 8.0 | 7.7 to 10.1 | 7.7 | 1.00 | 0 B |
| publish to listeners (singleton) | 1 | MediatR 12.5.0 | 134.6 | 125.6 to 142.1 | 129.8 | 16.88 | 288 B |
| publish to listeners (singleton) | 5 | VeloMediator | 57.6 | 56.5 to 59.0 | 54.9 | 1.29 | 0 B |
| publish to listeners (singleton) | 5 | VeloMediator (interceptor) | 41.8 | 41.2 to 42.8 | 40.4 | 0.92 | 0 B |
| publish to listeners (singleton) | 5 | Mediator 3.0.2 | 45.2 | 44.6 to 46.7 | 41.7 | 1.00 | 0 B |
| publish to listeners (singleton) | 5 | MediatR 12.5.0 | 359.7 | 352.9 to 371.3 | 346.4 | 7.93 | 896 B |
| publish to listeners (scoped) | 1 | VeloMediator | 186.4 | 181.7 to 194.5 | 175.1 | 0.38 | 368 B |
| publish to listeners (scoped) | 1 | Mediator 3.0.2 | 489.5 | 473.9 to 499.6 | 468.6 | 1.00 | 792 B |
| publish to listeners (scoped) | 1 | MediatR 12.5.0 | 342.6 | 324.2 to 353.7 | 320.1 | 0.70 | 632 B |
| publish to listeners (scoped) | 5 | VeloMediator | 528.6 | 524.0 to 540.0 | 498.6 | 0.45 | 824 B |
| publish to listeners (scoped) | 5 | Mediator 3.0.2 | 1186.9 | 1157.6 to 1199.5 | 1120.2 | 1.00 | 1720 B |
| publish to listeners (scoped) | 5 | MediatR 12.5.0 | 567.0 | 563.1 to 575.8 | 550.1 | 0.48 | 1240 B |
| scoped | 0 | Direct | 130.8 | 127.3 to 135.2 | 122.2 | 0.55 | 336 B |
| scoped | 0 | VeloMediator | 173.3 | 168.4 to 184.4 | 162.9 | 0.72 | 368 B |
| scoped | 0 | VeloMediator (scoped behaviors) | 173.2 | 167.0 to 185.4 | 163.2 | 0.72 | 368 B |
| scoped | 0 | Mediator 3.0.2 (transient behaviors) | 240.2 | 229.8 to 247.2 | 224.4 | 1.00 | 440 B |
| scoped | 0 | Mediator 3.0.2 (scoped behaviors) | 239.8 | 228.6 to 264.4 | 226.3 | 0.99 | 440 B |
| scoped | 0 | MediatR 12.5.0 | 296.4 | 284.9 to 314.5 | 279.1 | 1.23 | 544 B |
| scoped | 3 | Direct | 131.2 | 126.0 to 179.0 | 123.8 | 0.36 | 336 B |
| scoped | 3 | VeloMediator | 236.7 | 227.9 to 391.9 | 222.7 | 0.66 | 440 B |
| scoped | 3 | VeloMediator (scoped behaviors) | 450.8 | 433.1 to 732.9 | 431.8 | 1.26 | 800 B |
| scoped | 3 | Mediator 3.0.2 (transient behaviors) | 356.4 | 351.6 to 558.1 | 339.6 | 1.00 | 848 B |
| scoped | 3 | Mediator 3.0.2 (scoped behaviors) | 634.8 | 610.9 to 1017.0 | 602.2 | 1.77 | 1208 B |
| scoped | 3 | MediatR 12.5.0 | 538.5 | 513.0 to 813.8 | 509.9 | 1.50 | 1072 B |
| scoped | 6 | Direct | 129.9 | 127.6 to 139.8 | 123.1 | 0.29 | 336 B |
| scoped | 6 | VeloMediator | 292.8 | 285.1 to 311.4 | 276.4 | 0.64 | 512 B |
| scoped | 6 | VeloMediator (scoped behaviors) | 625.2 | 611.5 to 667.0 | 602.5 | 1.36 | 872 B |
| scoped | 6 | Mediator 3.0.2 (transient behaviors) | 456.6 | 450.4 to 477.2 | 439.3 | 1.00 | 1232 B |
| scoped | 6 | Mediator 3.0.2 (scoped behaviors) | 1018.8 | 1000.2 to 1086.0 | 977.2 | 2.25 | 2392 B |
| scoped | 6 | MediatR 12.5.0 | 676.8 | 649.1 to 713.0 | 652.5 | 1.48 | 1504 B |

A singleton "Direct" call is so cheap that the compiler removes most of it. Read it as "almost nothing".

## Start

A new process registers everything, builds the container, creates a scope and sends the first request, with three behaviors. Median of 31 processes for each row, started in turns. "Host" means that the diagnostics library of .NET is loaded before the clock starts, as in every ASP.NET Core application.

| Application | Messages | Library | Median ms | Range |
|---|---:|---|---:|---:|
| console | 10 | VeloMediator | 24.6 | 21.6 to 36.7 |
| console | 10 | Mediator 3.0.2 | 20.4 | 18.7 to 33.0 |
| console | 10 | MediatR 12.5.0 | 24.6 | 20.9 to 29.3 |
| console | 500 | VeloMediator | 69.6 | 65.5 to 154.4 |
| console | 500 | Mediator 3.0.2 | 83.1 | 76.4 to 232.4 |
| console | 500 | MediatR 12.5.0 | 87.7 | 81.7 to 127.4 |
| host | 10 | VeloMediator | 21.4 | 18.5 to 34.1 |
| host | 10 | Mediator 3.0.2 | 20.2 | 18.8 to 30.9 |
| host | 10 | MediatR 12.5.0 | 23.8 | 21.4 to 26.9 |
| host | 500 | VeloMediator | 65.7 | 61.0 to 241.2 |
| host | 500 | Mediator 3.0.2 | 83.8 | 76.6 to 187.6 |
| host | 500 | MediatR 12.5.0 | 86.5 | 81.1 to 158.9 |

With few messages, VeloMediator starts about 4 ms later than Mediator in a console program and about 1 ms later in a web application, which is less than the spread between runs. With 500 messages it is the fastest in both.

## Ready-made behaviors

These numbers do not compare libraries. They answer "what do I pay for the package instead of writing it myself?" Each scenario sends one scoped request whose handler returns at once: without a behavior, with the same work written around the call, and with the behavior. The log formats its text and throws it away, and the audit writer and the permission check do nothing, so only the overhead is left. Median of 5 processes, 300 rounds each, in turns like above.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Logging | No behavior | 188 ns | 181 ns to 189 ns |  | 400 B |
| Logging | By hand | 505 ns | 489 ns to 514 ns | 319 ns | 496 B |
| Logging | VeloMediator.Behaviors | 520 ns | 490 ns to 548 ns | 335 ns | 528 B |
| Audit | No behavior | 190 ns | 176 ns to 202 ns |  | 400 B |
| Audit | By hand | 398 ns | 386 ns to 411 ns | 209 ns | 512 B |
| Audit | VeloMediator.Behaviors | 475 ns | 450 ns to 485 ns | 284 ns | 624 B |
| Validation | No behavior | 191 ns | 189 ns to 267 ns |  | 400 B |
| Validation | By hand | 1526 ns | 1485 ns to 1661 ns | 1299 ns | 3512 B |
| Validation | VeloMediator.Behaviors | 1653 ns | 1585 ns to 1683 ns | 1417 ns | 3600 B |
| Authorization | No behavior | 198 ns | 187 ns to 219 ns |  | 400 B |
| Authorization | By hand | 261 ns | 252 ns to 283 ns | 62 ns | 424 B |
| Authorization | VeloMediator.Behaviors | 318 ns | 314 ns to 347 ns | 127 ns | 448 B |
| Caching, response found | No behavior | 215 ns | 197 ns to 224 ns |  | 400 B |
| Caching, response found | By hand | 193 ns | 186 ns to 199 ns | -22 ns | 168 B |
| Caching, response found | VeloMediator.Behaviors | 449 ns | 438 ns to 462 ns | 236 ns | 592 B |
| Timeout and retries, query | No behavior | 215 ns | 214 ns to 225 ns |  | 400 B |
| Timeout and retries, query | By hand | 864 ns | 854 ns to 890 ns | 644 ns | 400 B |
| Timeout and retries, query | VeloMediator.Behaviors | 989 ns | 966 ns to 1008 ns | 768 ns | 488 B |
| All six, command | No behavior | 201 ns | 198 ns to 217 ns |  | 400 B |
| All six, command | VeloMediator.Behaviors | 4869 ns | 4779 ns to 5072 ns | 4659 ns | 4496 B |
| All six, query found in the cache | No behavior | 216 ns | 200 ns to 225 ns |  | 400 B |
| All six, query found in the cache | VeloMediator.Behaviors | 1085 ns | 1063 ns to 1093 ns | 864 ns | 800 B |

- Validation is mostly FluentValidation, and "timeout and retries" is mostly Polly. The caller pays for them by hand as well.
- Caching shows the largest difference to code by hand, about 0.26 µs. The behavior builds a key that keeps message types and users apart, and lets a caller give up without stopping the handler for the others. The code by hand does neither. It never reaches the handler, which is why it can be as fast as no behavior at all.
- All six together cost more than the sum of the single rows. The reason was not examined.

## HTTP responses

`ToHttpResult` against `TypedResults` by hand, writing the response into memory, without a network. Both write the same body. Median of 5 processes.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Success (200) | By hand | 985 ns | 920 ns to 1422 ns |  | 1880 B |
| Success (200) | VeloMediator.AspNetCore | 1001 ns | 956 ns to 1509 ns | 28 ns | 1880 B |
| Failure (404, ProblemDetails) | By hand | 1980 ns | 1885 ns to 2606 ns |  | 2920 B |
| Failure (404, ProblemDetails) | VeloMediator.AspNetCore | 1915 ns | 1786 ns to 2460 ns | -145 ns | 2648 B |

## Commands with a database

One command writes one new row through EF Core 10. PostgreSQL 17 and SQL Server 2022 run in containers on the same machine, with their default settings. Median of 5 processes.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| PostgreSQL | By hand: SaveChanges only | 0.58 ms | 0.52 ms to 0.76 ms |  | 75362 B |
| PostgreSQL | By hand: transaction | 1.04 ms | 0.91 ms to 1.31 ms | 0.46 ms | 79189 B |
| PostgreSQL | TransactionBehavior | 1.03 ms | 0.91 ms to 1.32 ms | 0.45 ms | 80013 B |
| PostgreSQL | By hand: transaction and a row for a message | 1.08 ms | 0.94 ms to 1.41 ms | 0.50 ms | 86628 B |
| PostgreSQL | TransactionBehavior and outbox message | 1.18 ms | 1.01 ms to 1.55 ms | 0.60 ms | 96318 B |
| PostgreSQL | TransactionBehavior and IdempotencyBehavior | 1.79 ms | 1.58 ms to 2.37 ms | 1.21 ms | 99054 B |
| SQL Server | By hand: SaveChanges only | 1.08 ms | 1.05 ms to 1.45 ms |  | 114011 B |
| SQL Server | By hand: transaction | 1.88 ms | 1.83 ms to 2.57 ms | 0.82 ms | 118782 B |
| SQL Server | TransactionBehavior | 1.85 ms | 1.80 ms to 2.65 ms | 0.78 ms | 119569 B |
| SQL Server | By hand: transaction and a row for a message | 1.86 ms | 1.84 ms to 2.76 ms | 0.80 ms | 125184 B |
| SQL Server | TransactionBehavior and outbox message | 1.99 ms | 1.94 ms to 2.89 ms | 0.92 ms | 134515 B |
| SQL Server | TransactionBehavior and IdempotencyBehavior | 2.78 ms | 2.70 ms to 4.09 ms | 1.72 ms | 144678 B |

- `TransactionBehavior` and a transaction by hand take the same time. The transaction itself is what costs, against `SaveChanges` alone.
- The outbox message is written in the same `SaveChanges` as the row. "By hand" writes a plain row in its place, without headers or a trace.
- Idempotency costs the most, because it stores the key and the response in the same transaction, with round trips of their own.

### Outbox delivery

2,000 waiting messages with a handler that returns at once, for the throughput. For the delay, one message at a time in an idle application. One application instance, median of 5 processes.

| Database | Measure | Median | Range |
|---|---|---:|---:|
| PostgreSQL | Messages per second, parallelism 4 | 530/s | 498/s to 607/s |
| PostgreSQL | Messages per second, parallelism 16 | 1414/s | 960/s to 1558/s |
| PostgreSQL | Commit to handler, median | 3.65 ms | 3.12 ms to 4.33 ms |
| PostgreSQL | Commit to handler, 95th percentile | 4.69 ms | 3.91 ms to 5.47 ms |
| SQL Server | Messages per second, parallelism 4 | 368/s | 222/s to 405/s |
| SQL Server | Messages per second, parallelism 16 | 766/s | 615/s to 880/s |
| SQL Server | Commit to handler, median | 6.17 ms | 5.12 ms to 6.57 ms |
| SQL Server | Commit to handler, 95th percentile | 7.61 ms | 6.60 ms to 9.36 ms |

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
