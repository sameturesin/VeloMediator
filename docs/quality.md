# How well is it tested?

Measured on 2026-12-25 on .NET 10: the core at the end of Stage 3, the packages for behaviors and ASP.NET Core at the end of Stage 4, the package for EF Core at the end of Stage 5, and the migration tool on 2026-12-28.

| Measure | Result |
|---|---|
| Line coverage of `VeloMediator` and `VeloMediator.Abstractions` | 94.8 % (branches 87.1 %) |
| Line coverage of the generator and analyzers | 95.9 % |
| Line coverage of `VeloMediator.Behaviors` | 94.8 % (branches 90.8 %) |
| Line coverage of `VeloMediator.AspNetCore` | 100 % |
| Line coverage of `VeloMediator.EntityFrameworkCore` | 95.6 % (branches 85.4 %) |
| Line coverage of the tool `VeloMediator.Migration`, without generated code | 96.1 % (branches 88.5 %) |
| Mutation score of `VeloMediator` (Stryker.NET 5.2.0) | 79.7 %: 267 of 335 changes were noticed |

Every test of the core runs four times: on .NET 10 and 11, with and without interceptors. No mutation test was run for the three newer packages and the migration tool. CI also runs the tests on Windows, the samples as native AOT programs, and a new project built from the packages with the oldest supported SDK.

Each example for the migration tool is compiled before the change with MediatR 12.5.0 and after it with VeloMediator. CI also installs the tool from its package and compares the output of a small application before and after. One larger application was moved with the tool outside of CI ([ADR 0019](adr/0019-migration-tool.md)).

The tests of the EF Core package use SQL Server 2022 and PostgreSQL 17 in containers, never a substitute in memory. In some of them a separate process is killed before the commit, after the commit and during a delivery, and the test checks what is left. CI runs them on Linux only, because its Windows machines cannot run these containers. Long runs under heavy load, a real failover of a database cluster and SQL Server on Azure were not tested.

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
