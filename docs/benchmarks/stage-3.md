# Stage 3 measurements

Measured on 2026-12-25 with the code of this repository on a shared 4-core cloud machine (Intel Xeon 2.30 GHz, Ubuntu 24.04, .NET 10.0.16). Compared with Mediator 3.0.2 and MediatR 12.5.0. New since [Stage 1](stage-1.md): notifications, interceptors, and built-in telemetry, which nobody listens to here.

## Against the targets

"Time" is the time against Mediator. 0.72 means 28 % less, 1.20 means 20 % more. The target is at most 1.10.

| Target | Default | With interceptors |
|---|---|---|
| Singleton, synchronous: 0 B, whatever the number of behaviors or handlers | **Met**, guarded by tests | **Met** |
| Scoped request: not more memory than Mediator, clearly less than MediatR | **Met**: 368 / 440 / 512 B, Mediator 440 / 848 / 1232 B, MediatR 544 / 1072 / 1504 B with 0 / 3 / 6 behaviors | the same |
| Scoped notification, 1 / 5 handlers | **Met**: 368 / 824 B, Mediator 792 / 1720 B, MediatR 632 / 1240 B | the same |
| Time, scoped request with 0 / 3 / 6 behaviors | **Met**: 0.72 / 0.65 / 0.60 | not measured |
| Time, scoped notification with 1 / 5 handlers | **Met**: 0.39 / 0.46 | not measured |
| Time, really asynchronous handler | **Met**: 1.00 | not measured |
| Time, singleton with 3 / 6 behaviors | **Met**: 0.95 / 0.83 | **Met**: 0.59 / 0.58 |
| Time, singleton with 500 messages | **Met**: 0.77 | not measured |
| Time, singleton without behaviors | **Missed**: 1.43, about 3 ns | **Met**: 0.45 |
| Time, singleton notification with 1 / 5 handlers | **Missed**: 1.13 / 1.20, about 1 and 10 ns | **Met**: 0.46 / 0.86 |

So the default is slower than Mediator in three cases. All three are calls without I/O to handlers that return at once, and in all three an interceptor turns the result around. [Why it is not the default](../adr/0004-send-routing.md)

## How the numbers are made

The machine is shared, and its speed changes by a third within minutes. A tool that measures one library after another then compares moments, not libraries. So one process runs all libraries in turns of roughly a millisecond, 300 rounds, and rotates who goes first. The table shows the median over 9 processes. "Time against Mediator" is computed within each process before taking the median, so the speed of the machine cancels out. It can therefore differ a little from the quotient of the two medians.

All libraries get the same handler, the same behaviors that do nothing, and the same lifetimes. Mediator has its lifetime option set for each scenario. It is singleton by default; the scoped rows are for applications whose handlers use scoped services such as a `DbContext`. "Direct" calls the handler without a library. In the rows about publishing, all libraries call the handlers in order.

BenchmarkDotNet was used as an independent check in Stage 1 and agreed on the order in the scoped cases. It was not repeated here.

## Results

| Scenario | Behaviors or handlers | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |
|---|---:|---|---:|---:|---:|---:|---:|
| singleton | 0 | Direct | 0.8 | 0.3 to 0.9 | 0.3 | 0.09 | 0 B |
| singleton | 0 | VeloMediator | 12.3 | 8.4 to 14.5 | 7.9 | 1.43 | 0 B |
| singleton | 0 | VeloMediator (interceptor) | 4.0 | 2.6 to 4.6 | 2.0 | 0.45 | 0 B |
| singleton | 0 | Mediator 3.0.2 | 9.6 | 6.2 to 12.5 | 5.6 | 1.00 | 0 B |
| singleton | 0 | MediatR 12.5.0 | 101.0 | 76.0 to 107.3 | 72.5 | 11.06 | 200 B |
| singleton | 3 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.02 | 0 B |
| singleton | 3 | VeloMediator | 14.6 | 12.7 to 24.9 | 12.8 | 0.95 | 0 B |
| singleton | 3 | VeloMediator (interceptor) | 8.4 | 8.0 to 15.5 | 8.0 | 0.59 | 0 B |
| singleton | 3 | Mediator 3.0.2 | 14.2 | 12.3 to 30.5 | 13.6 | 1.00 | 0 B |
| singleton | 3 | MediatR 12.5.0 | 239.3 | 219.1 to 317.1 | 224.4 | 15.96 | 608 B |
| singleton | 6 | Direct | 0.3 | 0.3 to 0.3 | 0.3 | 0.01 | 0 B |
| singleton | 6 | VeloMediator | 29.6 | 19.7 to 36.4 | 19.1 | 0.83 | 0 B |
| singleton | 6 | VeloMediator (interceptor) | 20.4 | 13.6 to 26.9 | 13.9 | 0.58 | 0 B |
| singleton | 6 | Mediator 3.0.2 | 35.7 | 24.0 to 39.5 | 24.4 | 1.00 | 0 B |
| singleton | 6 | MediatR 12.5.0 | 436.0 | 329.6 to 468.5 | 390.3 | 12.28 | 944 B |
| singleton 500 messages | 0 | VeloMediator | 13.7 | 9.0 to 18.4 | 12.7 | 0.77 | 0 B |
| singleton 500 messages | 0 | Mediator 3.0.2 | 15.5 | 12.4 to 24.2 | 14.5 | 1.00 | 0 B |
| singleton 500 messages | 0 | MediatR 12.5.0 | 106.5 | 93.4 to 167.0 | 98.7 | 6.89 | 264 B |
| async singleton | 3 | Direct | 764.2 | 585.5 to 856.4 | 611.1 | 0.90 | 104 B |
| async singleton | 3 | VeloMediator | 838.9 | 684.8 to 939.4 | 712.6 | 1.00 | 104 B |
| async singleton | 3 | Mediator 3.0.2 | 839.4 | 685.0 to 926.4 | 660.4 | 1.00 | 104 B |
| async singleton | 3 | MediatR 12.5.0 | 998.9 | 934.0 to 1112.3 | 888.7 | 1.20 | 696 B |
| publish to listeners (singleton) | 1 | VeloMediator | 13.0 | 7.3 to 20.8 | 11.8 | 1.13 | 0 B |
| publish to listeners (singleton) | 1 | VeloMediator (interceptor) | 5.3 | 3.4 to 8.5 | 4.5 | 0.46 | 0 B |
| publish to listeners (singleton) | 1 | Mediator 3.0.2 | 11.9 | 6.5 to 17.6 | 10.0 | 1.00 | 0 B |
| publish to listeners (singleton) | 1 | MediatR 12.5.0 | 142.8 | 111.2 to 169.0 | 129.4 | 12.33 | 288 B |
| publish to listeners (singleton) | 5 | VeloMediator | 49.8 | 44.3 to 69.0 | 45.2 | 1.20 | 0 B |
| publish to listeners (singleton) | 5 | VeloMediator (interceptor) | 35.7 | 32.4 to 44.6 | 32.2 | 0.86 | 0 B |
| publish to listeners (singleton) | 5 | Mediator 3.0.2 | 40.0 | 34.4 to 65.1 | 35.1 | 1.00 | 0 B |
| publish to listeners (singleton) | 5 | MediatR 12.5.0 | 363.5 | 340.2 to 437.9 | 302.2 | 9.10 | 896 B |
| publish to listeners (scoped) | 1 | VeloMediator | 193.7 | 170.3 to 228.3 | 160.0 | 0.39 | 368 B |
| publish to listeners (scoped) | 1 | Mediator 3.0.2 | 548.7 | 420.9 to 594.5 | 406.2 | 1.00 | 792 B |
| publish to listeners (scoped) | 1 | MediatR 12.5.0 | 381.2 | 296.0 to 409.6 | 275.4 | 0.70 | 632 B |
| publish to listeners (scoped) | 5 | VeloMediator | 472.8 | 456.4 to 618.9 | 435.6 | 0.46 | 824 B |
| publish to listeners (scoped) | 5 | Mediator 3.0.2 | 1061.3 | 1017.1 to 1366.2 | 969.8 | 1.00 | 1720 B |
| publish to listeners (scoped) | 5 | MediatR 12.5.0 | 546.3 | 491.4 to 643.1 | 465.5 | 0.50 | 1240 B |
| scoped | 0 | Direct | 131.6 | 109.9 to 153.2 | 104.7 | 0.55 | 336 B |
| scoped | 0 | VeloMediator | 171.2 | 153.7 to 207.0 | 137.8 | 0.72 | 368 B |
| scoped | 0 | VeloMediator (scoped behaviors) | 177.0 | 156.1 to 206.3 | 137.4 | 0.73 | 368 B |
| scoped | 0 | Mediator 3.0.2 (transient behaviors) | 234.2 | 198.3 to 291.4 | 192.2 | 1.00 | 440 B |
| scoped | 0 | Mediator 3.0.2 (scoped behaviors) | 224.9 | 197.3 to 292.1 | 184.2 | 0.98 | 440 B |
| scoped | 0 | MediatR 12.5.0 | 269.9 | 248.5 to 354.9 | 233.2 | 1.21 | 544 B |
| scoped | 3 | Direct | 136.4 | 110.7 to 150.2 | 104.7 | 0.36 | 336 B |
| scoped | 3 | VeloMediator | 224.8 | 199.1 to 292.4 | 187.7 | 0.65 | 440 B |
| scoped | 3 | VeloMediator (scoped behaviors) | 419.1 | 367.1 to 526.5 | 360.0 | 1.21 | 800 B |
| scoped | 3 | Mediator 3.0.2 (transient behaviors) | 379.1 | 303.1 to 417.9 | 298.1 | 1.00 | 848 B |
| scoped | 3 | Mediator 3.0.2 (scoped behaviors) | 626.1 | 525.6 to 729.1 | 534.0 | 1.73 | 1208 B |
| scoped | 3 | MediatR 12.5.0 | 541.0 | 460.9 to 596.4 | 440.9 | 1.44 | 1072 B |
| scoped | 6 | Direct | 111.3 | 105.3 to 154.5 | 102.8 | 0.26 | 336 B |
| scoped | 6 | VeloMediator | 250.8 | 242.2 to 388.6 | 232.9 | 0.60 | 512 B |
| scoped | 6 | VeloMediator (scoped behaviors) | 533.0 | 504.1 to 785.5 | 506.5 | 1.26 | 872 B |
| scoped | 6 | Mediator 3.0.2 (transient behaviors) | 445.0 | 389.4 to 571.9 | 383.8 | 1.00 | 1232 B |
| scoped | 6 | Mediator 3.0.2 (scoped behaviors) | 921.6 | 850.0 to 1239.5 | 862.2 | 2.16 | 2392 B |
| scoped | 6 | MediatR 12.5.0 | 576.4 | 548.5 to 789.9 | 547.0 | 1.37 | 1504 B |

A singleton "Direct" call is so cheap that the compiler removes most of it. Read it as "almost nothing".

## Start

A new process registers everything, builds the container, creates a scope and sends the first request, with three behaviors. Median of 31 processes for each row, started in turns.

"Host" means that the diagnostics library of .NET is loaded before the clock starts, as in every ASP.NET Core application. In a bare console program VeloMediator is the first to load it, for its traces and metrics.

| Application | Messages | Library | Median ms | Range |
|---|---:|---|---:|---:|
| console | 10 | VeloMediator | 22.5 | 19.6 to 29.6 |
| console | 10 | Mediator 3.0.2 | 19.1 | 17.2 to 31.4 |
| console | 10 | MediatR 12.5.0 | 23.1 | 19.4 to 46.2 |
| console | 500 | VeloMediator | 65.8 | 56.8 to 106.6 |
| console | 500 | Mediator 3.0.2 | 81.8 | 72.4 to 137.2 |
| console | 500 | MediatR 12.5.0 | 73.2 | 67.7 to 103.5 |
| host | 10 | VeloMediator | 18.6 | 16.4 to 26.5 |
| host | 10 | Mediator 3.0.2 | 19.7 | 17.1 to 26.4 |
| host | 10 | MediatR 12.5.0 | 23.3 | 19.1 to 32.0 |
| host | 500 | VeloMediator | 61.9 | 53.9 to 101.1 |
| host | 500 | Mediator 3.0.2 | 82.7 | 69.8 to 131.2 |
| host | 500 | MediatR 12.5.0 | 92.9 | 70.1 to 158.3 |

With few messages, a console program starts about 3 ms later than with Mediator, and a web application at about the same time. With 500 messages VeloMediator is the fastest in both.

## Repeat it

```shell
cd benchmarks
./run-interleaved.sh 9            # all scenarios, 9 processes
./run-interleaved.sh 9 publish    # one group of scenarios
./run-cold.sh 31
python3 chart.py <saved table>    # the charts of the README
```
