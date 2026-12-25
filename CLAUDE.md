# VeloMediator: standing rules

Read `docs/PLAN.md` for the current stage and `docs/adr` for decisions.

## Priorities
Correctness and safety, then ease of learning and debugging, then performance, then features. Do not make the user API ugly for nanoseconds.

## Language
- Talk to the owner in plain Turkish. Code, XML documentation, commit messages, samples and repository texts are in English. `docs/YAYIN-ONCESI.md` and translations are the exceptions.
- Diagnostics are in English and localizable, with a Turkish translation.

## Never
- Open, read or copy source code of MediatR 13 or later. Benchmark only 12.5.0.
- Copy code from other projects. Ask first if a quotation is unavoidable, and record it in `THIRD-PARTY-NOTICES.md`.
- Put a name, address, rule or other information of an institution into code, packages, documents or commit history. Check the git author before committing.
- Mention an AI assistant in commit messages, trailers, or author and committer names.
- Run `dotnet nuget push` unless the owner says "yayımla" for that exact version.
- Store an API key in the repository or CI. Add license keys, usage tracking or remote control code.
- Delete or skip a test, or suppress a warning, to get a green build.
- Write a number that was not measured, or promise "free forever".
- Use the EF Core InMemory provider, or count tests as passed when Docker was missing.

## Ask the owner first
A breaking change of the public API, a new runtime dependency, a change of scope, publishing. Decide everything else and write an ADR.

## Technical rules
- `net10.0` libraries, tests on `net10.0` and `net11.0`. Generator and analyzer: `netstandard2.0`, `IIncrementalGenerator`, Roslyn 5.0.0.
- Nullable on, warnings as errors, central package management, AOT and trim compatible.
- Handlers are scoped by default. No provider state in statics. Never resolve a scoped service from the root provider.
- The core works without the add-on packages. An unused feature costs nothing at run time.
- Cancellation is passed everywhere and not logged as an error. Message content never goes to logs or traces.
- Test first. Small commits. Re-check the license of the exact version of every new package.

## Work
Stages run in order. Stop for approval after stages 0, 3, 4 and 5.
