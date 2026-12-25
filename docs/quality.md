# How well is it tested?

Measured on 2026-12-25 at the end of Stage 3, on .NET 10.

| Measure | Result |
|---|---|
| Line coverage of `VeloMediator` and `VeloMediator.Abstractions` | 94.8 % (branches 87.1 %) |
| Line coverage of the generator and analyzers | 95.9 % |
| Mutation score of `VeloMediator` (Stryker.NET 5.2.0) | 79.7 %: 267 of 335 changes were noticed |

Every runtime test runs four times: on .NET 10 and 11, with and without interceptors. CI also runs the tests on Windows, the samples as native AOT programs, and a new project built from the packages with the oldest supported SDK.

## Changes that no test noticed

All 68 were read. Stryker calls its support for our test platform a preview, so single results may be wrong.

| Number | Kind | Why |
|---:|---|---|
| 27 | Caches, hash function, fast paths | The result is the same, only slower. The benchmarks and the memory tests watch over the speed |
| 13 | `ConfigureAwait(false)` | Makes a difference only with a synchronization context, for example in WPF. Not tested |
| 10 | Registrations that only native AOT needs | Checked by the AOT samples in CI, which Stryker does not run |
| 7 | Details | For example the order of several errors of one parallel handler, or code that only releases resources |
| 4 | Interceptor entry points | Covered by the second test project, which Stryker does not run |
| 4 | Texts of configuration errors | Not worth a test |
| 3 | Names and settings of the telemetry objects | Tested, but created once for each process, so Stryker cannot change them in time |

## Repeat it

```shell
cd src/VeloMediator && dotnet stryker   # reads stryker-config.json
```
