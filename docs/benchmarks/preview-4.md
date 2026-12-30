# Measurements before 1.0.0-preview.4

Measured on 2026-12-30 with the code of commit `14ea585`, on a shared 4-core cloud machine (Intel Xeon 2.10 GHz, Ubuntu 24.04, .NET 10.0.16). The question was: **did the features since `1.0.0-preview.3` make anything slower?** So the code of preview.3 (which is that of preview.2) ran beside the new code on the same machine, in turns.

**This machine was slower and less steady than the one of the [measurements for preview.2](preview-2.md)**, so do not compare nanoseconds between the two pages. Compare within one table, or the "Time against Mediator".

In short:

- **The core did not become slower.** The position against Mediator is the same as before within the noise, and every allocation is the same to the byte.
- A scoped request takes 30 to 38 % less time than with Mediator and 43 to 57 % less than with MediatR. The start shows no difference that we could measure.
- The ready-made behaviors and `ToHttpResult` take the same time as before. `CachingBehavior` allocates 16 B more.
- **An outbox message costs a little more**: about 4.5 KB, and 0.04 ms (PostgreSQL) to 0.10 ms (SQL Server) in a command that takes 2.6 and 3.9 ms on this machine. The median throughput of the delivery was 2 to 8 % lower. The ranges overlap, so the exact size is uncertain.
- **The last missed target is met in release builds.** A singleton without behaviors whose type the compiler does not know took 1.4 to 1.5 times as long as with Mediator. Now it takes [0.55 times as long](#messages-whose-type-the-compiler-does-not-know). All other tables on this page are from before that change.

## preview.3 against this version

Time against Mediator 3.0.2, called through its interface, measured in the same process. Median of 10 processes for each version, alternating. The rows "scoped behaviors" are also compared with Mediator with transient behaviors, which is cheaper. With scoped behaviors on both sides, we take about 31 to 40 % less time.

| Scenario | Behaviors or handlers | Library | preview.3 | This version |
|---|---:|---|---:|---:|
| singleton | 0 | VeloMediator | 0.44 | 0.43 |
| singleton | 0 | VeloMediator (type unknown) | 1.45 | 1.51 |
| singleton | 3 | VeloMediator | 0.62 | 0.60 |
| singleton | 3 | VeloMediator (type unknown) | 1.02 | 0.99 |
| singleton | 6 | VeloMediator | 0.59 | 0.59 |
| singleton | 6 | VeloMediator (type unknown) | 0.82 | 0.84 |
| singleton 500 messages | 0 | VeloMediator | 0.34 | 0.35 |
| singleton 500 messages | 0 | VeloMediator (type unknown) | 0.80 | 0.82 |
| async singleton | 3 | VeloMediator | 0.98 | 0.98 |
| publish to listeners (singleton) | 1 | VeloMediator | 0.44 | 0.45 |
| publish to listeners (singleton) | 1 | VeloMediator (type unknown) | 1.05 | 1.06 |
| publish to listeners (singleton) | 5 | VeloMediator | 0.41 | 0.41 |
| publish to listeners (singleton) | 5 | VeloMediator (type unknown) | 0.45 | 0.45 |
| publish to listeners (scoped) | 1 | VeloMediator | 0.34 | 0.35 |
| publish to listeners (scoped) | 5 | VeloMediator | 0.42 | 0.42 |
| scoped | 0 | VeloMediator | 0.68 | 0.70 |
| scoped | 0 | VeloMediator (scoped behaviors) | 0.69 | 0.69 |
| scoped | 3 | VeloMediator | 0.63 | 0.63 |
| scoped | 3 | VeloMediator (scoped behaviors) | 1.22 | 1.21 |
| scoped | 6 | VeloMediator | 0.62 | 0.62 |
| scoped | 6 | VeloMediator (scoped behaviors) | 1.32 | 1.33 |

### Why the outbox costs more

- The table has four new columns, for the user, the group, the key and the place of a message ([ADR 0023](../adr/0023-outbox-user-and-order.md)). EF Core allocates objects for each column that it writes.
- There is a new index for ordered messages. The database keeps it up to date for all messages, also for those without a key. In a test with `pgbench` on PostgreSQL alone, writing and delivering a message took on average 0.02 ms longer with it, which is hardly more than the noise. An index only for messages with a key would avoid even that, but its condition would have to name the column in SQL, which breaks in applications that rename columns by a convention.
- The statement that takes due messages was not slower in a single check in PostgreSQL with 2,000 waiting messages without a key.

## Messages whose type the compiler does not know

The first measurement found the old gap again, so it was closed afterwards. Interceptors now also replace calls with a variable of a type such as `IRequest<T>`, and calls inside of generic code ([ADR 0004](../adr/0004-send-routing.md)). Measured in a second run on the same machine, with 10 processes of the code before and after, alternating. Each cell shows the median and the time against Mediator 3.0.2 in the same process.

| Scenario | Behaviors or handlers | Before | Now | Now, without interceptors | Mediator 3.0.2 |
|---|---:|---:|---:|---:|---:|
| singleton | 0 | 12.0 ns, 1.44 | 4.5 ns, **0.55** | 12.1 ns, 1.53 | 8.0 ns |
| singleton | 3 | 17.9 ns, 0.93 | 13.6 ns, **0.75** | 19.0 ns, 1.03 | 18.7 ns |
| singleton | 6 | 25.9 ns, 0.80 | 22.5 ns, **0.70** | 27.2 ns, 0.85 | 32.4 ns |
| singleton 500 messages | 0 | 13.9 ns, 0.78 | 8.1 ns, **0.45** | 13.7 ns, 0.77 | 18.0 ns |
| publish to listeners (singleton) | 1 | 11.1 ns, 1.02 | 7.5 ns, **0.69** | not measured | 10.9 ns |
| publish to listeners (singleton) | 5 | 21.1 ns, 0.42 | 20.4 ns, **0.41** | not measured | 49.3 ns |

- Nothing is allocated in any of these rows, as before.
- **Without interceptors the gap is still there**: 1.53, about 4 ns, for a singleton without behaviors. This concerns debug builds, projects that switch interceptors off, and libraries that were built without the generator. The time goes into the call of a generic method through an interface, which only a replaced call avoids. Leaving out the type check in our own code was tried and gained nothing measurable.

## The core, compared with other libraries

The method is that of [preview.2](preview-2.md#how-the-numbers-are-made), with 10 processes.

| Scenario | Behaviors | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |
|---|---:|---|---:|---:|---:|---:|---:|
| singleton | 0 | Direct | 0.4 | 0.4 to 0.7 | 0.3 | 0.05 | 0 B |
| singleton | 0 | VeloMediator | 3.6 | 3.1 to 6.3 | 2.7 | 0.43 | 0 B |
| singleton | 0 | VeloMediator (type unknown) | 12.4 | 11.8 to 21.1 | 11.2 | 1.51 | 0 B |
| singleton | 0 | Mediator 3.0.2 | 8.1 | 7.9 to 15.6 | 7.3 | 1.00 | 0 B |
| singleton | 0 | Mediator 3.0.2 (concrete class) | 1.5 | 1.1 to 2.1 | 1.0 | 0.16 | 0 B |
| singleton | 0 | MediatR 12.5.0 | 89.9 | 86.5 to 138.6 | 86.8 | 11.13 | 200 B |
| singleton | 3 | Direct | 0.4 | 0.4 to 0.7 | 0.3 | 0.02 | 0 B |
| singleton | 3 | VeloMediator | 12.4 | 10.9 to 19.5 | 11.4 | 0.60 | 0 B |
| singleton | 3 | VeloMediator (type unknown) | 19.2 | 17.7 to 32.5 | 18.1 | 0.99 | 0 B |
| singleton | 3 | Mediator 3.0.2 | 19.0 | 17.2 to 32.0 | 18.3 | 1.00 | 0 B |
| singleton | 3 | Mediator 3.0.2 (concrete class) | 12.4 | 10.4 to 19.8 | 12.1 | 0.65 | 0 B |
| singleton | 3 | MediatR 12.5.0 | 287.2 | 277.0 to 446.0 | 278.6 | 14.91 | 608 B |
| singleton | 6 | Direct | 0.5 | 0.4 to 0.7 | 0.4 | 0.01 | 0 B |
| singleton | 6 | VeloMediator | 24.7 | 18.4 to 36.5 | 18.1 | 0.59 | 0 B |
| singleton | 6 | VeloMediator (type unknown) | 34.8 | 25.8 to 50.0 | 25.6 | 0.84 | 0 B |
| singleton | 6 | Mediator 3.0.2 | 41.7 | 31.6 to 54.3 | 31.9 | 1.00 | 0 B |
| singleton | 6 | Mediator 3.0.2 (concrete class) | 31.4 | 23.4 to 41.0 | 23.9 | 0.75 | 0 B |
| singleton | 6 | MediatR 12.5.0 | 516.1 | 405.6 to 635.3 | 408.9 | 12.20 | 944 B |
| singleton 500 messages | 0 | VeloMediator | 7.9 | 5.2 to 14.7 | 6.7 | 0.35 | 0 B |
| singleton 500 messages | 0 | VeloMediator (type unknown) | 17.6 | 12.7 to 27.1 | 14.2 | 0.82 | 0 B |
| singleton 500 messages | 0 | Mediator 3.0.2 | 17.7 | 15.9 to 34.6 | 16.6 | 1.00 | 0 B |
| singleton 500 messages | 0 | MediatR 12.5.0 | 123.1 | 111.8 to 221.5 | 117.9 | 7.02 | 264 B |
| async singleton | 3 | Direct | 1059.4 | 982.7 to 1122.9 | 675.3 | 0.92 | 104 B |
| async singleton | 3 | VeloMediator | 1128.8 | 1062.1 to 1201.8 | 781.9 | 0.98 | 104 B |
| async singleton | 3 | Mediator 3.0.2 | 1152.0 | 1080.6 to 1218.8 | 846.2 | 1.00 | 104 B |
| async singleton | 3 | MediatR 12.5.0 | 1391.5 | 1285.2 to 1586.2 | 1237.4 | 1.22 | 696 B |
| publish to listeners (singleton) | 1 | VeloMediator | 3.8 | 3.5 to 4.5 | 3.5 | 0.45 | 0 B |
| publish to listeners (singleton) | 1 | VeloMediator (type unknown) | 8.8 | 8.6 to 10.8 | 8.6 | 1.06 | 0 B |
| publish to listeners (singleton) | 1 | Mediator 3.0.2 | 8.3 | 8.2 to 9.8 | 8.2 | 1.00 | 0 B |
| publish to listeners (singleton) | 1 | MediatR 12.5.0 | 138.5 | 131.6 to 178.5 | 134.7 | 16.78 | 288 B |
| publish to listeners (singleton) | 5 | VeloMediator | 23.6 | 18.9 to 31.2 | 19.2 | 0.41 | 0 B |
| publish to listeners (singleton) | 5 | VeloMediator (type unknown) | 25.5 | 21.1 to 35.5 | 21.0 | 0.45 | 0 B |
| publish to listeners (singleton) | 5 | Mediator 3.0.2 | 52.7 | 47.8 to 73.7 | 48.0 | 1.00 | 0 B |
| publish to listeners (singleton) | 5 | MediatR 12.5.0 | 398.4 | 372.0 to 547.7 | 383.8 | 7.58 | 896 B |
| publish to listeners (scoped) | 1 | VeloMediator | 182.0 | 180.1 to 281.5 | 170.6 | 0.35 | 368 B |
| publish to listeners (scoped) | 1 | Mediator 3.0.2 | 536.0 | 518.0 to 940.5 | 509.8 | 1.00 | 792 B |
| publish to listeners (scoped) | 1 | MediatR 12.5.0 | 364.0 | 352.1 to 642.2 | 348.1 | 0.68 | 632 B |
| publish to listeners (scoped) | 5 | VeloMediator | 542.6 | 533.1 to 888.9 | 527.2 | 0.42 | 824 B |
| publish to listeners (scoped) | 5 | Mediator 3.0.2 | 1285.5 | 1251.3 to 2161.7 | 1250.0 | 1.00 | 1720 B |
| publish to listeners (scoped) | 5 | MediatR 12.5.0 | 625.0 | 605.2 to 990.9 | 601.4 | 0.48 | 1240 B |
| scoped | 0 | Direct | 143.6 | 137.7 to 185.8 | 132.2 | 0.55 | 336 B |
| scoped | 0 | VeloMediator | 180.6 | 178.9 to 241.6 | 169.9 | 0.70 | 368 B |
| scoped | 0 | VeloMediator (scoped behaviors) | 180.1 | 176.7 to 233.0 | 169.1 | 0.69 | 368 B |
| scoped | 0 | Mediator 3.0.2 (transient behaviors) | 260.6 | 250.9 to 347.1 | 247.2 | 1.00 | 440 B |
| scoped | 0 | Mediator 3.0.2 (scoped behaviors) | 259.9 | 249.8 to 371.2 | 243.9 | 1.00 | 440 B |
| scoped | 0 | MediatR 12.5.0 | 314.2 | 303.4 to 455.6 | 294.9 | 1.21 | 544 B |
| scoped | 3 | Direct | 138.6 | 133.8 to 145.1 | 131.4 | 0.36 | 336 B |
| scoped | 3 | VeloMediator | 243.4 | 231.1 to 248.8 | 229.1 | 0.63 | 440 B |
| scoped | 3 | VeloMediator (scoped behaviors) | 464.1 | 453.6 to 475.8 | 449.8 | 1.21 | 800 B |
| scoped | 3 | Mediator 3.0.2 (transient behaviors) | 384.8 | 374.2 to 396.8 | 370.4 | 1.00 | 848 B |
| scoped | 3 | Mediator 3.0.2 (scoped behaviors) | 676.6 | 655.4 to 688.0 | 652.3 | 1.76 | 1208 B |
| scoped | 3 | MediatR 12.5.0 | 559.1 | 544.8 to 589.0 | 543.7 | 1.46 | 1072 B |
| scoped | 6 | Direct | 139.0 | 131.8 to 202.8 | 131.7 | 0.28 | 336 B |
| scoped | 6 | VeloMediator | 303.0 | 293.6 to 518.0 | 290.5 | 0.62 | 512 B |
| scoped | 6 | VeloMediator (scoped behaviors) | 653.2 | 641.1 to 1103.8 | 638.3 | 1.33 | 872 B |
| scoped | 6 | Mediator 3.0.2 (transient behaviors) | 495.2 | 482.1 to 777.5 | 481.1 | 1.00 | 1232 B |
| scoped | 6 | Mediator 3.0.2 (scoped behaviors) | 1087.7 | 1057.5 to 1778.2 | 1066.4 | 2.21 | 2392 B |
| scoped | 6 | MediatR 12.5.0 | 708.4 | 693.5 to 1148.8 | 686.0 | 1.44 | 1504 B |

## Start

Median of the first request in a new process, with three behaviors. The applications with 10 messages ran more often, because their difference is small. "Middle half" is the range without the fastest and the slowest quarter.

| Application | Messages | Library | Median ms | Middle half | Processes |
|---|---:|---|---:|---:|---:|
| console | 10 | VeloMediator preview.3 | 27.5 | 23.6 to 30.2 | 111 |
| console | 10 | VeloMediator, this version | 26.9 | 23.1 to 30.8 | 111 |
| console | 10 | Mediator 3.0.2 | 29.0 | 24.0 to 31.9 | 111 |
| console | 10 | MediatR 12.5.0 | 30.1 | 28.2 to 32.5 | 111 |
| console | 500 | VeloMediator preview.3 | 74.0 | 69.7 to 100.9 | 31 |
| console | 500 | VeloMediator, this version | 72.5 | 69.0 to 77.0 | 31 |
| console | 500 | Mediator 3.0.2 | 93.3 | 87.5 to 111.0 | 31 |
| console | 500 | MediatR 12.5.0 | 95.8 | 94.0 to 100.2 | 31 |
| host | 10 | VeloMediator preview.3 | 26.1 | 21.6 to 29.5 | 111 |
| host | 10 | VeloMediator, this version | 26.9 | 22.2 to 30.5 | 111 |
| host | 10 | Mediator 3.0.2 | 28.6 | 23.1 to 31.8 | 111 |
| host | 10 | MediatR 12.5.0 | 30.2 | 28.5 to 33.9 | 111 |
| host | 500 | VeloMediator preview.3 | 71.6 | 69.5 to 84.6 | 31 |
| host | 500 | VeloMediator, this version | 71.5 | 68.6 to 86.9 | 31 |
| host | 500 | Mediator 3.0.2 | 99.5 | 88.5 to 128.3 | 31 |
| host | 500 | MediatR 12.5.0 | 96.1 | 93.3 to 99.8 | 31 |

Compared in pairs, the application with 500 messages starts about 20 ms earlier than with Mediator. With 10 messages it is about 1.5 ms, but in the console application the 95 % interval still includes zero.

## Ready-made behaviors

Median of 6 processes. What is compared, and why, is explained [on the page of preview.2](preview-2.md#ready-made-behaviors).

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Logging | No behavior | 321 ns | 209 ns to 378 ns |  | 400 B |
| Logging | By hand | 851 ns | 600 ns to 1026 ns | 524 ns | 496 B |
| Logging | VeloMediator.Behaviors | 933 ns | 635 ns to 1107 ns | 605 ns | 528 B |
| Audit | No behavior | 303 ns | 225 ns to 345 ns |  | 400 B |
| Audit | By hand | 598 ns | 494 ns to 696 ns | 282 ns | 512 B |
| Audit | VeloMediator.Behaviors | 740 ns | 580 ns to 881 ns | 433 ns | 624 B |
| Validation | No behavior | 294 ns | 218 ns to 433 ns |  | 400 B |
| Validation | By hand | 2879 ns | 1754 ns to 3041 ns | 2507 ns | 3512 B |
| Validation | VeloMediator.Behaviors | 3304 ns | 2105 ns to 3770 ns | 3020 ns | 3600 B |
| Authorization | No behavior | 326 ns | 253 ns to 398 ns |  | 400 B |
| Authorization | By hand | 403 ns | 335 ns to 496 ns | 83 ns | 424 B |
| Authorization | VeloMediator.Behaviors | 504 ns | 432 ns to 668 ns | 188 ns | 448 B |
| Caching, response found | No behavior | 357 ns | 248 ns to 472 ns |  | 400 B |
| Caching, response found | By hand | 330 ns | 214 ns to 453 ns | -27 ns | 168 B |
| Caching, response found | VeloMediator.Behaviors | 806 ns | 572 ns to 1109 ns | 450 ns | 608 B |
| Timeout and retries, query | No behavior | 277 ns | 244 ns to 430 ns |  | 400 B |
| Timeout and retries, query | By hand | 1040 ns | 979 ns to 1775 ns | 774 ns | 400 B |
| Timeout and retries, query | VeloMediator.Behaviors | 1222 ns | 1123 ns to 2097 ns | 945 ns | 488 B |
| All six, command | No behavior | 274 ns | 240 ns to 393 ns |  | 400 B |
| All six, command | VeloMediator.Behaviors | 6607 ns | 5246 ns to 12870 ns | 6339 ns | 4512 B |
| All six, query found in the cache | No behavior | 326 ns | 242 ns to 396 ns |  | 400 B |
| All six, query found in the cache | VeloMediator.Behaviors | 1688 ns | 1191 ns to 2098 ns | 1361 ns | 816 B |

## HTTP responses

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| Success (200) | By hand | 1773 ns | 1706 ns to 1860 ns |  | 1880 B |
| Success (200) | VeloMediator.AspNetCore | 1771 ns | 1653 ns to 1877 ns | -5 ns | 1880 B |
| Failure (404, ProblemDetails) | By hand | 3228 ns | 3033 ns to 4344 ns |  | 2920 B |
| Failure (404, ProblemDetails) | VeloMediator.AspNetCore | 3071 ns | 2840 ns to 3997 ns | -210 ns | 2648 B |

## Commands with a database

PostgreSQL 17 (6 processes) and SQL Server 2022 (5 processes), in containers on the same machine, one at a time.

| Scenario | Code | Median | Range | Added to the first row | Allocated |
|---|---|---:|---:|---:|---:|
| PostgreSQL | By hand: SaveChanges only | 1.15 ms | 1.06 ms to 1.18 ms |  | 75198 B |
| PostgreSQL | By hand: transaction | 2.13 ms | 1.95 ms to 2.28 ms | 0.98 ms | 78998 B |
| PostgreSQL | TransactionBehavior | 2.12 ms | 1.99 ms to 2.16 ms | 0.96 ms | 80276 B |
| PostgreSQL | By hand: transaction and a row for a message | 2.25 ms | 2.11 ms to 2.35 ms | 1.13 ms | 86438 B |
| PostgreSQL | TransactionBehavior and outbox message | 2.56 ms | 2.40 ms to 2.64 ms | 1.40 ms | 100988 B |
| PostgreSQL | TransactionBehavior and IdempotencyBehavior | 3.72 ms | 3.53 ms to 3.86 ms | 2.57 ms | 99170 B |
| SQL Server | By hand: SaveChanges only | 1.91 ms | 1.79 ms to 2.04 ms |  | 113998 B |
| SQL Server | By hand: transaction | 3.39 ms | 3.25 ms to 3.67 ms | 1.53 ms | 118823 B |
| SQL Server | TransactionBehavior | 3.31 ms | 3.29 ms to 3.69 ms | 1.52 ms | 119911 B |
| SQL Server | By hand: transaction and a row for a message | 3.46 ms | 3.40 ms to 3.83 ms | 1.61 ms | 125197 B |
| SQL Server | TransactionBehavior and outbox message | 3.85 ms | 3.68 ms to 4.25 ms | 1.99 ms | 139030 B |
| SQL Server | TransactionBehavior and IdempotencyBehavior | 5.20 ms | 4.96 ms to 5.62 ms | 3.30 ms | 144944 B |

### Outbox delivery

| Database | Measure | Median | Range |
|---|---|---:|---:|
| PostgreSQL | Messages per second, parallelism 4 | 367/s | 327/s to 387/s |
| PostgreSQL | Messages per second, parallelism 16 | 1014/s | 895/s to 1053/s |
| PostgreSQL | Commit to handler, median | 5.98 ms | 5.67 ms to 6.18 ms |
| PostgreSQL | Commit to handler, 95th percentile | 7.38 ms | 7.30 ms to 7.73 ms |
| SQL Server | Messages per second, parallelism 4 | 266/s | 234/s to 286/s |
| SQL Server | Messages per second, parallelism 16 | 577/s | 509/s to 657/s |
| SQL Server | Commit to handler, median | 8.47 ms | 8.03 ms to 9.37 ms |
| SQL Server | Commit to handler, 95th percentile | 10.61 ms | 9.91 ms to 14.47 ms |

## Read them with care

- Single processes were up to twice as slow as others, probably because of other work on the same hardware. That is why only the ratios within one process are compared between the versions.
- Allocated bytes are exact in the parts without a database.
- **Not measured are the new features themselves**: ordered messages, tags with a distributed cache, feature switches, recurring commands, the audit table, behaviors for streams, and `VeloMediator.AI`. Not measured either: several application instances, a database over a network, and .NET 11.

## Repeat it

The commands are on [the page of preview.2](preview-2.md#repeat-it). To compare two versions, build `benchmarks` in a `git worktree` of each, and start their processes in turns.
