# Stage 1 measurements

Measured on 2026-12-25 with the code of this repository on a shared 4-core cloud machine (Intel Xeon 2.30 GHz, Ubuntu 24.04, .NET 10.0.16, BenchmarkDotNet 0.15.8). Compared with Mediator 3.0.2 and MediatR 12.5.0.

## Against the targets

| Target | Result |
|---|---|
| Singleton, synchronous send allocates 0 B, whatever the number of behaviors | **Met**, guarded by a test |
| Scoped: not more memory than Mediator, clearly less than MediatR | **Met**: 368 / 440 / 512 B, Mediator 440 / 848 / 1232 B, MediatR 544 / 1072 / 1504 B with 0 / 3 / 6 behaviors |
| Not more than 10 % slower than Mediator, scoped | **Met**: 31 to 35 % less time |
| The same, singleton with 3 or 6 behaviors | **Met**: 4 % and 16 % less time |
| The same, singleton with 500 messages, no behaviors | **Met**, about equal: 5 % more time in this run, 30 % less in an earlier one |
| The same, really asynchronous handler | **Met**: equal |
| The same, singleton without behaviors | **Missed**: 10.8 against 7.3 ns. See ADR 0004 |
| Start of an application | 10 messages: about equal. 500 messages: 56 against 74 ms |

Notifications come in Stage 3 and are not measured yet. No run on `net11.0` yet.

## How the numbers are made

The machine is shared, and its speed changes by a third within minutes. A tool that measures one library after another then compares moments, not libraries. So there are two measurements:

- **Interleaved comparison**, used for all statements above. One process runs all libraries in turns of roughly a millisecond, 300 rounds, and rotates who goes first. The table shows the median over 9 processes (15 for the asynchronous rows). "Time against Mediator" is computed within each process before taking the median, so the speed of the machine cancels out. It can therefore differ a little from the quotient of the two medians.
- **BenchmarkDotNet**, 5 processes for each benchmark, as an independent check. It agrees on the order in the scoped cases; in the others the errors are often as large as the differences.

All libraries get the same handler, the same behaviors that do nothing, and the same lifetimes. Mediator is a source generator too, with its lifetime option set for each scenario. Mediator is singleton by default; the scoped rows are for applications whose handlers use scoped services such as a `DbContext`. "Direct" calls the handler without a library, in the same scope for the scoped rows.

## Interleaved comparison

| Scenario | Behaviors | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |
|---|---:|---|---:|---:|---:|---:|---:|
| singleton | 0 | Direct | 0.8 | 0.3 to 1.0 | 0.3 | 0.10 | 0 B |
| singleton | 0 | VeloMediator | 10.8 | 8.8 to 15.0 | 8.3 | 1.47 | 0 B |
| singleton | 0 | Mediator 3.0.2 | 7.3 | 5.8 to 9.9 | 5.7 | 1.00 | 0 B |
| singleton | 0 | MediatR 12.5.0 | 93.6 | 68.9 to 104.5 | 70.2 | 11.54 | 200 B |
| singleton | 3 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.02 | 0 B |
| singleton | 3 | VeloMediator | 15.6 | 12.5 to 27.0 | 13.7 | 0.96 | 0 B |
| singleton | 3 | Mediator 3.0.2 | 14.5 | 13.5 to 25.1 | 13.3 | 1.00 | 0 B |
| singleton | 3 | MediatR 12.5.0 | 278.9 | 222.3 to 311.2 | 243.0 | 15.33 | 608 B |
| singleton | 6 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.01 | 0 B |
| singleton | 6 | VeloMediator | 31.4 | 18.5 to 35.0 | 27.9 | 0.84 | 0 B |
| singleton | 6 | Mediator 3.0.2 | 37.9 | 23.8 to 38.5 | 33.9 | 1.00 | 0 B |
| singleton | 6 | MediatR 12.5.0 | 447.4 | 337.5 to 463.4 | 433.7 | 12.05 | 944 B |
| singleton 500 messages | 0 | VeloMediator | 19.3 | 13.3 to 22.9 | 14.0 | 1.05 | 0 B |
| singleton 500 messages | 0 | Mediator 3.0.2 | 18.4 | 11.6 to 21.5 | 11.5 | 1.00 | 0 B |
| singleton 500 messages | 0 | MediatR 12.5.0 | 133.5 | 98.9 to 138.4 | 104.1 | 7.14 | 264 B |
| async singleton | 3 | Direct | 911.3 | 664.1 to 1208.9 | 489.0 | 0.89 | 104 B |
| async singleton | 3 | VeloMediator | 1022.0 | 743.6 to 1415.5 | 621.1 | 1.00 | 104 B |
| async singleton | 3 | Mediator 3.0.2 | 990.6 | 752.1 to 1404.5 | 589.6 | 1.00 | 104 B |
| async singleton | 3 | MediatR 12.5.0 | 1397.3 | 1132.9 to 1854.0 | 968.4 | 1.38 | 632 B |
| scoped | 0 | Direct | 143.2 | 137.7 to 173.8 | 108.2 | 0.52 | 336 B |
| scoped | 0 | VeloMediator | 191.9 | 183.8 to 226.7 | 146.8 | 0.69 | 368 B |
| scoped | 0 | VeloMediator (scoped behaviors) | 188.2 | 177.7 to 222.3 | 141.8 | 0.68 | 368 B |
| scoped | 0 | Mediator 3.0.2 (transient behaviors) | 283.7 | 245.7 to 311.5 | 208.4 | 1.00 | 440 B |
| scoped | 0 | Mediator 3.0.2 (scoped behaviors) | 280.4 | 254.1 to 308.1 | 206.2 | 0.99 | 440 B |
| scoped | 0 | MediatR 12.5.0 | 337.8 | 313.5 to 382.2 | 244.8 | 1.20 | 544 B |
| scoped | 3 | Direct | 137.6 | 122.5 to 161.8 | 111.7 | 0.34 | 336 B |
| scoped | 3 | VeloMediator | 263.6 | 210.0 to 303.8 | 197.9 | 0.65 | 440 B |
| scoped | 3 | VeloMediator (scoped behaviors) | 503.2 | 392.4 to 553.8 | 378.5 | 1.22 | 800 B |
| scoped | 3 | Mediator 3.0.2 (transient behaviors) | 412.4 | 362.4 to 450.3 | 321.4 | 1.00 | 848 B |
| scoped | 3 | Mediator 3.0.2 (scoped behaviors) | 715.0 | 588.8 to 783.8 | 564.1 | 1.73 | 1208 B |
| scoped | 3 | MediatR 12.5.0 | 572.4 | 501.7 to 650.2 | 459.8 | 1.42 | 1072 B |
| scoped | 6 | Direct | 136.8 | 116.6 to 146.7 | 110.1 | 0.26 | 336 B |
| scoped | 6 | VeloMediator | 339.3 | 263.7 to 378.9 | 243.6 | 0.65 | 512 B |
| scoped | 6 | VeloMediator (scoped behaviors) | 722.2 | 602.0 to 776.5 | 526.8 | 1.39 | 872 B |
| scoped | 6 | Mediator 3.0.2 (transient behaviors) | 518.1 | 485.5 to 555.0 | 408.1 | 1.00 | 1232 B |
| scoped | 6 | Mediator 3.0.2 (scoped behaviors) | 1156.1 | 950.6 to 1256.0 | 890.2 | 2.23 | 2392 B |
| scoped | 6 | MediatR 12.5.0 | 739.6 | 602.0 to 778.6 | 569.4 | 1.38 | 1504 B |

A singleton "Direct" call is so cheap that the compiler removes most of it. Read it as "almost nothing".

## Start

A new process registers everything, builds the container, creates a scope and sends the first request, with three behaviors. The container library itself is loaded before the clock starts, because all three need it. Median of 25 processes for each library, started in turns.

| Messages | Library | Median ms | Range |
|---:|---|---:|---:|
| 10 | Velo | 16.7 | 12.2 to 20.2 |
| 10 | Mediator | 16.2 | 14.7 to 25.5 |
| 10 | MediatR | 21.6 | 18.7 to 28.8 |
| 500 | Velo | 56.0 | 48.7 to 80.7 |
| 500 | Mediator | 73.6 | 67.7 to 102.0 |
| 500 | MediatR | 78.1 | 67.2 to 102.3 |

## BenchmarkDotNet

The scoped benchmarks are `async` methods that return a `Task`, which adds 72 B to every row compared with the table above.

### Singleton

| Method         | Behaviors | Mean        | Error      | StdDev     | Median      | Min         | Ratio  | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------- |---------- |------------:|-----------:|-----------:|------------:|------------:|-------:|--------:|-------:|----------:|------------:|
| Direct         | 0         |   0.7185 ns |  0.1995 ns |  0.3441 ns |   0.6790 ns |   0.0579 ns |   1.68 |    2.66 |      - |         - |          NA |
| VeloMediator   | 0         |  12.0258 ns |  1.7794 ns |  3.0215 ns |  10.4828 ns |   9.1945 ns |  28.06 |   40.13 |      - |         - |          NA |
| Mediator_3_0_2 | 0         |  10.8483 ns |  1.0680 ns |  1.8422 ns |  10.0116 ns |   9.1100 ns |  25.31 |   35.35 |      - |         - |          NA |
| MediatR_12_5_0 | 0         |  92.5175 ns | 10.9484 ns | 18.2923 ns |  81.9044 ns |  71.3077 ns | 215.87 |  303.65 |      - |     200 B |          NA |
|                |           |             |            |            |             |             |        |         |        |           |             |
| Direct         | 3         |   1.2515 ns |  0.2230 ns |  0.3963 ns |   1.2636 ns |   0.6012 ns |   1.12 |    0.54 |      - |         - |          NA |
| VeloMediator   | 3         |  20.5032 ns |  4.2453 ns |  7.4353 ns |  16.6492 ns |  11.7763 ns |  18.29 |    9.45 |      - |         - |          NA |
| Mediator_3_0_2 | 3         |  23.1017 ns |  2.2731 ns |  3.9812 ns |  21.6683 ns |  18.8581 ns |  20.60 |    8.13 |      - |         - |          NA |
| MediatR_12_5_0 | 3         | 233.0837 ns | 15.9067 ns | 27.0107 ns | 220.5673 ns | 198.4515 ns | 207.88 |   77.20 | 0.0023 |     608 B |          NA |
|                |           |             |            |            |             |             |        |         |        |           |             |
| Direct         | 6         |   1.1580 ns |  0.3416 ns |  0.5800 ns |   1.4294 ns |   0.3083 ns |   1.51 |    1.44 |      - |         - |          NA |
| VeloMediator   | 6         |  22.8461 ns |  3.1867 ns |  5.3243 ns |  20.8087 ns |  17.1282 ns |  29.87 |   23.30 |      - |         - |          NA |
| Mediator_3_0_2 | 6         |  41.2215 ns |  3.5544 ns |  6.2253 ns |  41.9573 ns |  26.7273 ns |  53.90 |   40.38 |      - |         - |          NA |
| MediatR_12_5_0 | 6         | 338.8244 ns | 21.0555 ns | 36.3197 ns | 333.7532 ns | 291.3375 ns | 443.00 |  326.91 | 0.0033 |     944 B |          NA |

### Singleton, 500 messages, no behaviors

| Method         | Mean     | Error    | StdDev    | Median   | Min       | Ratio | RatioSD | Allocated | Alloc Ratio |
|--------------- |---------:|---------:|----------:|---------:|----------:|------:|--------:|----------:|------------:|
| VeloMediator   | 10.57 ns | 0.780 ns |  1.259 ns | 10.26 ns |  9.465 ns |  1.01 |    0.15 |         - |          NA |
| Mediator_3_0_2 | 13.75 ns | 1.805 ns |  3.162 ns | 12.50 ns | 11.610 ns |  1.32 |    0.32 |         - |          NA |
| MediatR_12_5_0 | 85.66 ns | 6.533 ns | 11.443 ns | 82.72 ns | 70.233 ns |  8.19 |    1.31 |     200 B |          NA |

### Asynchronous handler, 3 singleton behaviors

| Method         | Mean     | Error     | StdDev    | Median   | Min      | Ratio | RatioSD | Allocated | Alloc Ratio |
|--------------- |---------:|----------:|----------:|---------:|---------:|------:|--------:|----------:|------------:|
| Direct         | 1.354 μs | 0.1051 μs | 0.1812 μs | 1.363 μs | 1.097 μs |  1.02 |    0.18 |     223 B |        1.00 |
| VeloMediator   | 1.519 μs | 0.1923 μs | 0.3368 μs | 1.425 μs | 1.147 μs |  1.14 |    0.29 |     222 B |        1.00 |
| Mediator_3_0_2 | 1.283 μs | 0.0485 μs | 0.0849 μs | 1.273 μs | 1.139 μs |  0.96 |    0.14 |     220 B |        0.99 |
| MediatR_12_5_0 | 1.646 μs | 0.1821 μs | 0.3141 μs | 1.519 μs | 1.368 μs |  1.24 |    0.28 |     736 B |        3.30 |

### Scoped

| Method                            | Behaviors | Mean       | Error    | StdDev    | Median     | Min      | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|---------------------------------- |---------- |-----------:|---------:|----------:|-----------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct                            | 0         |   150.7 ns |  6.95 ns |  11.99 ns |   147.8 ns | 131.5 ns |  1.01 |    0.11 | 0.0014 |     408 B |        1.00 |
| VeloMediator                      | 0         |   197.1 ns | 11.25 ns |  19.10 ns |   195.0 ns | 171.7 ns |  1.32 |    0.16 |      - |     440 B |        1.08 |
| VeloMediator_ScopedBehaviors      | 0         |   210.3 ns | 13.89 ns |  24.68 ns |   202.8 ns | 169.0 ns |  1.40 |    0.20 |      - |     440 B |        1.08 |
| Mediator_3_0_2_TransientBehaviors | 0         |   284.9 ns | 16.18 ns |  27.92 ns |   274.7 ns | 249.0 ns |  1.90 |    0.23 |      - |     512 B |        1.25 |
| Mediator_3_0_2_ScopedBehaviors    | 0         |   279.2 ns | 15.65 ns |  25.72 ns |   271.0 ns | 236.6 ns |  1.86 |    0.22 |      - |     512 B |        1.25 |
| MediatR_12_5_0                    | 0         |   320.3 ns | 19.59 ns |  33.79 ns |   325.0 ns | 252.4 ns |  2.14 |    0.28 |      - |     616 B |        1.51 |
|                                   |           |            |          |           |            |          |       |         |        |           |             |
| Direct                            | 3         |   169.7 ns |  7.49 ns |  13.11 ns |   171.7 ns | 143.0 ns |  1.01 |    0.11 |      - |     408 B |        1.00 |
| VeloMediator                      | 3         |   268.7 ns | 18.40 ns |  32.22 ns |   266.7 ns | 216.7 ns |  1.59 |    0.23 |      - |     512 B |        1.25 |
| VeloMediator_ScopedBehaviors      | 3         |   508.7 ns | 44.37 ns |  77.71 ns |   506.7 ns | 418.0 ns |  3.02 |    0.51 |      - |     872 B |        2.14 |
| Mediator_3_0_2_TransientBehaviors | 3         |   367.6 ns | 22.56 ns |  40.09 ns |   362.6 ns | 316.1 ns |  2.18 |    0.29 |      - |     920 B |        2.25 |
| Mediator_3_0_2_ScopedBehaviors    | 3         |   752.5 ns | 24.43 ns |  41.48 ns |   760.4 ns | 592.5 ns |  4.46 |    0.43 |      - |    1280 B |        3.14 |
| MediatR_12_5_0                    | 3         |   505.7 ns | 47.28 ns |  80.29 ns |   508.6 ns | 412.3 ns |  3.00 |    0.53 |      - |    1144 B |        2.80 |
|                                   |           |            |          |           |            |          |       |         |        |           |             |
| Direct                            | 6         |   159.1 ns | 11.14 ns |  18.91 ns |   155.0 ns | 134.8 ns |  1.01 |    0.16 | 0.0014 |     408 B |        1.00 |
| VeloMediator                      | 6         |   303.5 ns | 19.95 ns |  34.42 ns |   305.2 ns | 256.7 ns |  1.93 |    0.30 |      - |     584 B |        1.43 |
| VeloMediator_ScopedBehaviors      | 6         |   725.4 ns | 51.79 ns |  89.33 ns |   780.0 ns | 566.0 ns |  4.62 |    0.76 |      - |     944 B |        2.31 |
| Mediator_3_0_2_TransientBehaviors | 6         |   510.5 ns | 44.17 ns |  76.18 ns |   516.7 ns | 407.0 ns |  3.25 |    0.60 | 0.0044 |    1304 B |        3.20 |
| Mediator_3_0_2_ScopedBehaviors    | 6         | 1,070.6 ns | 71.49 ns | 127.08 ns | 1,090.1 ns | 894.5 ns |  6.81 |    1.10 | 0.0092 |    2464 B |        6.04 |
| MediatR_12_5_0                    | 6         |   675.6 ns | 55.11 ns |  95.06 ns |   693.9 ns | 543.4 ns |  4.30 |    0.77 |      - |    1576 B |        3.86 |

## What changed since the prototype

BenchmarkDotNet, prototype mean against current median, from different runs on the same day and machine, so small differences mean nothing. Memory is comparable.

| Case | Prototype | Now |
|---|---:|---:|
| Scoped, 0 behaviors | 263 ns, 448 B | 195 ns, 440 B |
| Scoped, 3 behaviors | 552 ns, 880 B | 267 ns, 512 B |
| Scoped, 6 behaviors | 878 ns, 952 B | 305 ns, 584 B |

Most of it comes from transient behaviors as the default (ADR 0005), the rest from generated node classes (ADR 0003) and a cheaper table (ADR 0004).

## Repeat it

```shell
cd benchmarks
./run-interleaved.sh 9          # all scenarios, 9 processes
./run-interleaved.sh 15 async   # one scenario
./run-cold.sh 25
python3 generate.py && dotnet run -c Release --project VeloMediator.Benchmarks -- --filter '*'
python3 chart.py <saved table>  # the charts of the README
```

## After Stage 2

Modules, behavior shapes and failures did not change the picture. A shorter run on the same day (5 processes) against Mediator, as the ratio of the times: singleton 1.35 / 0.92 / 0.82 with 0 / 3 / 6 behaviors, 500 messages 0.84, asynchronous 0.99, scoped 0.72 / 0.68 / 0.67. The memory columns are identical. Start (15 processes): 14.6 against 17.9 ms with 10 messages, 62.5 against 84.7 ms with 500.
