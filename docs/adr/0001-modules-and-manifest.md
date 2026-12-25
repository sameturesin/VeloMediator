# ADR 0001: Modules and manifest

Status: accepted for Stage 1, pending approval of the plan

## Problem

Handlers live in several projects and should stay `internal`. One generator in the host cannot name internal types. A generator in every project must not produce colliding types.

## Decision

- Every project that has handlers declares one class: `[MediatorModule] public sealed partial class OrdersModule;`. The generator adds the registration code to it, so it can use internal handlers.
- The generator also writes assembly attributes: which module the assembly has, and each message with its response type and kind. The generator of a referencing host reads them. They are never read at run time.
- The host calls `m.AddModule<OrdersModule>()`. If a referenced assembly has a manifest and its module is not added, the host gets a warning on its `AddMediator` call.
- There is no `AddMediator` method generated into user code. That avoids ambiguous calls when `InternalsVisibleTo` is used.

## Evidence

`prototypes/HostA` and `prototypes/HostB` share the Orders module with different compositions. `prototypes/Checks` repeats the diagnostics with full and with reference assemblies: the host generator sees `typeof(InternalType)` in the attributes in both cases.

## Consequences

- One extra line for each project.
- Internal type names are visible in assembly metadata. They already were.
- A contracts project without handlers has no manifest. The host must scan its public message types to report a missing handler. Stage 2 work.
- `AddModule` calls hidden in another assembly are not seen by the host generator. The warning must be suppressible for that case.
