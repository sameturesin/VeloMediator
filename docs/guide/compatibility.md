# Versions and compatibility

From `1.0.0` on, version numbers follow [Semantic Versioning](https://semver.org/). In short: an update within 1.x needs no change in your code.

| Part | Within 1.x |
|---|---|
| Public types and methods | None is removed or changed. Your code compiles, and assemblies built with an older 1.x keep working without a new build |
| Interfaces, for example `ISender` or `IAuditWriter` | May get new members, always with a default implementation, so that your own implementations and test doubles still compile |
| Generated code in your modules | Keeps working with a newer runtime package. So you can update one project of a solution before the others |
| Behavior without an error in your code | Stays as documented. A correction of something that contradicts the documentation is not a breaking change, and the [changelog](../../CHANGELOG.md) names it |
| Diagnostics | May get new warnings, which stop a build with `TreatWarningsAsErrors`. A new error only appears for code that would fail at run time anyway |
| Tables of `VeloMediator.EntityFrameworkCore` | May get new columns or tables. The changelog says so at the top of the version, and `dotnet ef migrations add` writes the migration. No column is removed |
| Stored data: outbox messages, idempotency keys | Stays readable by newer versions. [Your own message types](efcore.md#names-and-versions) are your part |
| Names of traces, metrics, their tags, and failure codes | Stay. New ones may be added |
| .NET versions | None that Microsoft supports is dropped. Dropping one needs a new major version |

Not covered, because it is not meant for your code:

- the namespace `VeloMediator.Internal`. Generated code uses it, so it stays compatible for that code only
- constructors of the ready-made behaviors. The container calls them, and they may get new parameters
- the text of errors, warnings, logs and generated files, and the format of the message map

## When something has to go

It is marked with `[Obsolete]` in a minor version first, with the replacement in the message. It is removed in the next major version at the earliest.

## Which versions get corrections

The latest minor version of the latest major version. See [SECURITY.md](../../SECURITY.md).

Use the same version for all VeloMediator packages.
