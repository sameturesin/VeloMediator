# Third-party notices

VeloMediator contains no code copied from other projects.

The packages depend on `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Hosting.Abstractions` (MIT, Microsoft), which NuGet installs separately. `VeloMediator.Behaviors` also depends on `FluentValidation` (Apache-2.0), `Microsoft.Extensions.Caching.Abstractions` and `Microsoft.Extensions.Resilience` (both MIT, Microsoft); the last one brings `Polly` (BSD-3-Clause). Tools used only to build, test and measure are not part of the packages; they are listed with their licenses in [ADR 0008](docs/adr/0008-dependencies-and-licenses.md).
