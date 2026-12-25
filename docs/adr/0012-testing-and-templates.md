# ADR 0012: Test package and templates

Status: accepted, implemented in Stage 3

## Decision

- `VeloMediator.Testing` has two tools: `FakeMediator` for classes that send messages, and `RecordMessages` for tests with the real pipeline. Both share the assertions of `MessageLog`.
- An unexpected request to the fake throws. A silent default response would hide mistakes.
- The planned `PipelineHost`, which would build a container with one handler, was dropped. It would need `Microsoft.Extensions.DependencyInjection`, a new dependency, and saves only two lines, because handlers are created on demand anyway.
- The package depends on no test framework. Failed assertions throw `MessageAssertionException`.
- `VeloMediator.Templates` contains item templates, not project templates: a project template ages with every SDK.
- `build/check-package.sh` compiles every template against the packed packages in CI.
