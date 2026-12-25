# Stage 0 measurements

Prototype code, not the library. Measured on 2026-12-25 on a shared 4-core cloud machine (Intel Xeon 2.30 GHz, Ubuntu 24.04, .NET 10.0.16, BenchmarkDotNet 0.15.8). The machine is noisy: some rows have errors above 10 % of the mean, and repeated runs differ by more. Memory columns are reliable; read small time differences as "about equal".

## Against the targets of the brief

| Target | Result |
|---|---|
| Singleton, synchronous send allocates 0 B, whatever the number of behaviors | **Met**: 0 B with 0, 3 and 6 behaviors |
| Scoped: not more memory than Mediator, clearly less than MediatR 12.5.0 | **Met**: 448 / 880 / 952 B, Mediator 512 / 1280 / 2464 B, MediatR 616 / 1504 / 2736 B |
| Not more than 10 % slower than Mediator, scoped | **Met** in this run: 4 % slower without behaviors (within the error), faster with 3 and 6 |
| Not more than 10 % slower than Mediator, singleton, no behaviors | **Missed**: 12.0 ns against 7.0 ns |
| The same with 3 behaviors | Met in this run: 17.9 against 20.8 ns, but the error of the latter is 5.6 ns |
| The same with 6 behaviors | **Missed** in this run: 49.2 ± 6.2 against 24.5 ns. Two shorter runs on the same day gave 30.1 against 33.6 and 32.3 against 38.4 ns. Inconclusive on this machine |
| Really asynchronous handler | Inconclusive: the errors are larger than the differences. Memory equals Mediator |

The 5 ns gap without behaviors is the lookup by message type and two checked casts. Replacing one cast with an unchecked one gave no measurable gain, so it was not kept. See ADR 0004 for the options.

Not measured yet: notifications, 500 messages in a warm process, a run on `net11.0`.

## Singleton send

| Method                   | Behaviors | Mean        | Error      | StdDev     | Ratio  | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------- |---------- |------------:|-----------:|-----------:|-------:|--------:|-------:|----------:|------------:|
| Direct                   | 0         |   0.9274 ns |  0.0309 ns |  0.0289 ns |   1.00 |    0.04 |      - |         - |          NA |
| VeloMediator             | 0         |  12.0407 ns |  0.0728 ns |  0.0646 ns |  12.99 |    0.40 |      - |         - |          NA |
| VeloMediator_Intercepted | 0         |   4.8258 ns |  0.0326 ns |  0.0289 ns |   5.21 |    0.16 |      - |         - |          NA |
| Mediator_302             | 0         |   7.0161 ns |  0.0268 ns |  0.0224 ns |   7.57 |    0.23 |      - |         - |          NA |
| MediatR_1250             | 0         |  80.9742 ns |  1.9180 ns |  1.7941 ns |  87.39 |    3.27 | 0.0004 |     200 B |          NA |
| ChainOnly_Delegate       | 0         |   2.7732 ns |  0.5066 ns |  0.4738 ns |   2.99 |    0.50 |      - |         - |          NA |
| ChainOnly_Interface      | 0         |   2.3544 ns |  0.1555 ns |  0.1455 ns |   2.54 |    0.17 |      - |         - |          NA |
| ChainOnly_StructGeneric  | 0         |   6.8261 ns |  0.7640 ns |  0.6380 ns |   7.37 |    0.70 |      - |         - |          NA |
|                          |           |             |            |            |        |         |        |           |             |
| Direct                   | 3         |   0.6297 ns |  0.0281 ns |  0.0263 ns |   1.00 |    0.06 |      - |         - |          NA |
| VeloMediator             | 3         |  17.9176 ns |  0.1296 ns |  0.1149 ns |  28.50 |    1.12 |      - |         - |          NA |
| VeloMediator_Intercepted | 3         |  14.2411 ns |  2.0017 ns |  1.8724 ns |  22.65 |    3.02 |      - |         - |          NA |
| Mediator_302             | 3         |  20.7620 ns |  5.6138 ns |  5.2511 ns |  33.02 |    8.19 |      - |         - |          NA |
| MediatR_1250             | 3         | 267.3399 ns | 16.3769 ns | 15.3190 ns | 425.20 |   28.82 | 0.0013 |     608 B |          NA |
| ChainOnly_Delegate       | 3         |   6.8590 ns |  0.7217 ns |  0.6751 ns |  10.91 |    1.12 |      - |         - |          NA |
| ChainOnly_Interface      | 3         |   9.1166 ns |  0.1593 ns |  0.1330 ns |  14.50 |    0.60 |      - |         - |          NA |
| ChainOnly_StructGeneric  | 3         |  45.7712 ns |  0.6086 ns |  0.5082 ns |  72.80 |    2.94 |      - |         - |          NA |
|                          |           |             |            |            |        |         |        |           |             |
| Direct                   | 6         |   1.1983 ns |  0.2269 ns |  0.1772 ns |   1.03 |    0.29 |      - |         - |          NA |
| VeloMediator             | 6         |  49.2460 ns |  6.1824 ns |  5.7830 ns |  42.51 |   11.25 |      - |         - |          NA |
| VeloMediator_Intercepted | 6         |  35.0612 ns |  4.8987 ns |  4.5823 ns |  30.27 |    8.19 |      - |         - |          NA |
| Mediator_302             | 6         |  24.4950 ns |  0.2105 ns |  0.1969 ns |  21.14 |    5.02 |      - |         - |          NA |
| MediatR_1250             | 6         | 337.5435 ns | 15.5434 ns | 14.5393 ns | 291.38 |   70.28 | 0.0033 |     944 B |          NA |
| ChainOnly_Delegate       | 6         |  10.1153 ns |  0.8040 ns |  0.7520 ns |   8.73 |    2.17 |      - |         - |          NA |
| ChainOnly_Interface      | 6         |  17.6383 ns |  1.0210 ns |  0.9551 ns |  15.23 |    3.71 |      - |         - |          NA |
| ChainOnly_StructGeneric  | 6         | 141.3335 ns | 18.4875 ns | 17.2932 ns | 122.00 |   32.55 |      - |         - |          NA |

`ChainOnly` rows call the chain without a mediator, a table or the message type check, so compare them with each other only. The struct generic chain asks the container for each behavior on every call; the other two were built once.

## Scoped send (create scope, resolve sender, send, dispose)

| Method                  | Behaviors | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------ |---------- |-----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct                  | 0         |   175.0 ns |  22.19 ns |  20.76 ns |  1.01 |    0.17 | 0.0009 |     408 B |        1.00 |
| VeloMediator            | 0         |   263.3 ns |   3.34 ns |   2.96 ns |  1.52 |    0.18 | 0.0013 |     448 B |        1.10 |
| Mediator_302            | 0         |   254.0 ns |  27.26 ns |  25.49 ns |  1.47 |    0.23 | 0.0017 |     512 B |        1.25 |
| MediatR_1250            | 0         |   341.5 ns |  23.85 ns |  22.31 ns |  1.98 |    0.27 | 0.0014 |     616 B |        1.51 |
| ChainOnly_Delegate      | 0         |   201.5 ns |  27.79 ns |  25.99 ns |  1.17 |    0.20 | 0.0016 |     472 B |        1.16 |
| ChainOnly_Interface     | 0         |   172.8 ns |  18.45 ns |  17.26 ns |  1.00 |    0.15 | 0.0016 |     432 B |        1.06 |
| ChainOnly_StructGeneric | 0         |   164.4 ns |  30.82 ns |  27.32 ns |  0.95 |    0.19 | 0.0008 |     408 B |        1.00 |
|                         |           |            |           |           |       |         |        |           |             |
| Direct                  | 3         |   181.1 ns |   6.88 ns |   6.44 ns |  1.00 |    0.05 | 0.0008 |     408 B |        1.00 |
| VeloMediator            | 3         |   552.1 ns |  61.52 ns |  57.54 ns |  3.05 |    0.33 | 0.0026 |     880 B |        2.16 |
| Mediator_302            | 3         |   734.9 ns |   8.71 ns |   8.15 ns |  4.06 |    0.15 | 0.0036 |    1280 B |        3.14 |
| MediatR_1250            | 3         |   822.4 ns |  27.58 ns |  25.80 ns |  4.55 |    0.21 | 0.0040 |    1504 B |        3.69 |
| ChainOnly_Delegate      | 3         |   577.9 ns |  56.36 ns |  52.71 ns |  3.19 |    0.30 | 0.0028 |    1192 B |        2.92 |
| ChainOnly_Interface     | 3         |   543.2 ns |  10.81 ns |   9.58 ns |  3.00 |    0.12 | 0.0028 |     960 B |        2.35 |
| ChainOnly_StructGeneric | 3         |   450.7 ns |   7.49 ns |   5.85 ns |  2.49 |    0.09 | 0.0023 |     840 B |        2.06 |
|                         |           |            |           |           |       |         |        |           |             |
| Direct                  | 6         |   182.7 ns |   1.83 ns |   1.72 ns |  1.00 |    0.01 | 0.0009 |     408 B |        1.00 |
| VeloMediator            | 6         |   878.3 ns | 137.47 ns | 128.59 ns |  4.81 |    0.68 |      - |     952 B |        2.33 |
| Mediator_302            | 6         | 1,043.3 ns |  34.24 ns |  28.60 ns |  5.71 |    0.16 | 0.0063 |    2464 B |        6.04 |
| MediatR_1250            | 6         | 1,334.1 ns | 204.12 ns | 190.94 ns |  7.30 |    1.01 | 0.0054 |    2736 B |        6.71 |
| ChainOnly_Delegate      | 6         |   734.4 ns |  12.09 ns |  11.31 ns |  4.02 |    0.07 | 0.0038 |    1552 B |        3.80 |
| ChainOnly_Interface     | 6         |   774.0 ns |   6.97 ns |   6.52 ns |  4.24 |    0.05 | 0.0032 |    1128 B |        2.76 |
| ChainOnly_StructGeneric | 6         |   797.7 ns |   7.85 ns |   7.34 ns |  4.37 |    0.06 |      - |     912 B |        2.24 |

## Handler that really suspends, 3 behaviors, singleton

| Method       | Mean     | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|------------- |---------:|----------:|----------:|------:|--------:|----------:|------------:|
| Direct       | 1.464 μs | 0.2275 μs | 0.2128 μs |  1.02 |    0.21 |     218 B |        1.00 |
| VeloMediator | 1.642 μs | 0.2176 μs | 0.2035 μs |  1.15 |    0.22 |     222 B |        1.02 |
| Mediator_302 | 2.109 μs | 0.3318 μs | 0.3104 μs |  1.47 |    0.31 |     223 B |        1.02 |
| MediatR_1250 | 1.893 μs | 0.4633 μs | 0.4334 μs |  1.32 |    0.36 |     736 B |        3.38 |

## Cold start

New process each time: registration, provider build, scope and first send. Scoped, 3 behaviors, median of 15 interleaved launches. Time is taken inside the process, so runtime startup is not included.

| Messages | VeloMediator | Mediator 3.0.2 | MediatR 12.5.0 |
|---:|---:|---:|---:|
| 10 | 46.0 ms (40 to 63) | 54.2 ms (42 to 64) | 51.7 ms (45 to 74) |
| 500 | 64.9 ms (54 to 81) | 104.0 ms (93 to 134) | 100.2 ms (90 to 144) |

Mediator ran with its default eager caching. Its lazy mode exists only in the 3.1 previews.

## Not a fair fight yet

The prototype has no telemetry, notifications or streams. Stage 1 to 3 add work to the send path, and the numbers are taken again.
