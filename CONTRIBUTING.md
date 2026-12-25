# Contributing

Bug reports, questions and ideas are welcome as [issues](https://github.com/sameturesin/VeloMediator/issues). Report security problems [privately](SECURITY.md).

## Pull requests

> [!IMPORTANT]
> Pull requests from outside are **not merged yet**. They need a contributor license agreement (CLA), and its text is still being prepared. An issue with a small program that shows the problem helps us most until then.

Once the agreement is available:

1. Open an issue first, unless the change is a small correction. It avoids work that does not fit the [plan](docs/PLAN.md).
2. Write a test that fails without your change.
3. Keep the build free of warnings. Do not suppress warnings, and do not skip tests.
4. Keep commits small, with messages in English that say what changes.
5. Do not copy code from other projects, whatever their license. Do not use the source code of MediatR 13 or later in any way.

## Building

You need the .NET 11 SDK and the .NET 10 runtime.

```shell
dotnet build VeloMediator.slnx
dotnet test --solution VeloMediator.slnx
```

| Folder | Content |
|---|---|
| `src/VeloMediator.Abstractions` | Interfaces and attributes. Handler and message projects need only this |
| `src/VeloMediator` | The runtime |
| `src/VeloMediator.Generator`, `src/VeloMediator.CodeFixes` | The generator, the analyzers and their fixes |
| `src/VeloMediator.Testing`, `templates` | Test helpers and `dotnet new` templates |
| `tests`, `samples`, `benchmarks` | What the names say. `VeloMediator.Interceptor.Tests` compiles the runtime tests a second time with interceptors |
| `docs/adr` | Why things are as they are |

A change of the public API shows up in `PublicAPI.Unshipped.txt`; the build fails until the file is right. A new diagnostic needs English and Turkish text, a page in `docs/diagnostics`, and tests with and without the problem.

Claims about performance need numbers from `benchmarks/run-interleaved.sh`, with the code before and after.
