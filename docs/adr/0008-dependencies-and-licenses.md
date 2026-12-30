# ADR 0008: Dependencies and licenses

Status: accepted. Checked on 2026-12-25 against nuget.org.

## Decision

- **Dependency floor.** Packages target `net10.0` and depend on the `10.0.x` versions of `Microsoft.Extensions.*` and EF Core, although `11.x` exists. A `net10.0` application is then not forced to upgrade. The `net11.0` test run uses the `11.x` versions.
- **Roslyn 5.0.0** for the generator. It is what SDK 10.0.100 contains; a generator built against a newer version does not load there.
- **Benchmarks** pin `MediatR` to `[12.5.0]`.

## Runtime dependencies in use

`Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.0 and `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 (both MIT). The second one is for the background queue (ADR 0006).

Added in Stage 4, only for `VeloMediator.Behaviors`: FluentValidation 12.2.0 (Apache-2.0), Microsoft.Extensions.Caching.Abstractions 10.0.0 (MIT; it contains the abstract `HybridCache`, so the implementation is the choice of the application) and Microsoft.Extensions.Resilience 10.0.0 (MIT; brings Polly, BSD-3-Clause). `VeloMediator.AspNetCore` uses only the shared framework.

Added in Stage 5, only for `VeloMediator.EntityFrameworkCore`: Microsoft.EntityFrameworkCore.Relational 10.0.0 (MIT). The provider is the choice of the application. Tests and samples also use Microsoft.EntityFrameworkCore.SqlServer 10.0.16 and 11.0.1 (MIT), Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4 and 11.0.0 (PostgreSQL license), and Testcontainers.MsSql and Testcontainers.PostgreSql 4.17.0 (MIT).

Added after Stage 5, only for the tool `VeloMediator.Migration`: Microsoft.CodeAnalysis.CSharp 5.0.0 (MIT). A tool package contains its dependencies, so these files are inside of it; see `THIRD-PARTY-NOTICES.md`. Its tests compile examples against MediatR 12.5.0 (Apache-2.0).

Added on 2026-12-30, only for `VeloMediator.AI`: Microsoft.Extensions.AI.Abstractions 10.0.0 (MIT, no further dependency on `net10.0` outside of the shared framework). Its tests also use Microsoft.Extensions.AI 10.0.0 and 11.1.0 (MIT) and, on `net11.0`, ModelContextProtocol.Core 2.5.0 (Apache-2.0).

## Test and build tools

xunit.v3 4.0.4 (Apache-2.0), Shouldly 4.3.0 (BSD-3-Clause), Testcontainers 4.17.0 (MIT), BenchmarkDotNet 0.15.8 (MIT), coverlet 10.1.1 (MIT), Stryker.NET 5.2.0 (Apache-2.0, read from the license file in the package).

Added in Stage 3: Microsoft.Sbom.Targets 4.1.13 (MIT), only while packing. Samples: Microsoft.EntityFrameworkCore.Sqlite, Microsoft.AspNetCore.Mvc.Testing and Microsoft.Extensions.Logging.Abstractions 10.0.16 (all MIT).

Removed in Stage 1: Verify 33.9.4. Its license is MIT, but its build asks for a paid sponsorship or a property that declares an exemption. Snapshot tests use a helper of about 40 lines instead.

Not used: FluentAssertions 8 and later (commercial), Microsoft.Testing.Extensions.CodeCoverage (license file, not an open source expression).

## Other libraries, facts checked

- MediatR: 12.5.0 is Apache-2.0 on nuget.org. From 13.0.0 the package has a license file instead. The vendor describes it as RPL-1.5 or commercial. The current version is 15.0.0.
- Mediator: 3.0.2 is the latest stable version (MIT), 3.1.0-rc.1 the latest preview.
