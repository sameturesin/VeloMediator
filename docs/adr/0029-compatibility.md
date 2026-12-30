# ADR 0029: What stays the same within 1.x

Status: accepted. The owner approved the change of `AddToOutbox` on 2026-12-30.

## Context

A mediator is referenced by every project of a solution, and modules arrive as compiled assemblies from other teams. Two of them may be built with different versions, and NuGet picks the newer runtime package. So source compatibility is not enough.

## Decision

- **The public API is frozen with `1.0.0`:** source and binary. The analyzer of public APIs compares each build with `PublicAPI.Shipped.txt`. From the first version after `1.0.0` on, the packages are also validated against the published `1.0.0`.
- **Generated code calls public members of `VeloMediator.Internal`.** These are frozen too, because they are called by assemblies that nobody builds again. They are hidden from completion and not meant for people.
- **Interfaces get new members only with a default implementation,** as `IQueryCatalog` and `IRestorableRequestUser` avoid the question by being interfaces of their own.
- **Constructors of ready-made behaviors are excluded.** `CachingBehavior` needed two new parameters within one preview. The classes are sealed and created by the container, so nobody else has a reason to call them.
- **The database, stored data, names of telemetry and failure codes are part of the promise,** since migrations, dashboards and clients depend on them. The text of errors is not.
- **`AddToOutbox(message)` returns the identifier** like the overload with a time. A return type cannot be changed later. The call in existing code stays as it is, but must be compiled again.

The version for users is in the [guide](../guide/compatibility.md).

**Rejected:** separate version numbers for each package, because nobody could tell which ones fit together.

## Verified

A module built with `1.0.0` runs with a later runtime package: `build/check-package.sh` builds the modules of `samples/ModularSample` with the published `1.0.0` and runs them, without building them again, in an application that uses the new packages. Added with `1.1.0`.
