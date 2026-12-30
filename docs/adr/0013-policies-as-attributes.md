# ADR 0013: Policies are attributes on messages

Status: accepted, implemented in Stage 4

## Decision

- Permission, cache scope and retries are attributes in `VeloMediator.Abstractions`. Contract projects then need no reference to `VeloMediator.Behaviors` and its dependencies.
- An attribute does nothing by itself. A behavior states with `[Honors(typeof(X))]` that it carries it out, and the analyzer compares both for every message of the application. A permission that nobody checks is an error (VMED025), other attributes without effect are a warning (VMED026). Behaviors written by the user take part in the same way.
- The check runs where `AddMediator` is called, because only this project sees all modules and behaviors.
- `[RequirePermission]` is inherited by derived messages. The others are not: a cache key of a base type would miss the properties of the derived one.
- `IHasFailure` is a second interface next to `IFailureResult<TSelf>` instead of a new member of it, so the contract of ADR 0007 did not change. VMED031 reports a type that has only the first.
- Audit and logging get type names, codes and exception type names. There is no option to include the content.
- A failed audit entry is logged as an error and does not change the result of the command, which has already happened. An application that must not work without audit writes the entry in the transaction of the command itself (planned with Stage 5).

## Rejected

- Policies in the registration, such as `m.For<GetOrder>().Cache(...)`: far from the message, and invisible for the analyzer.
- Turning VMED030, which demands a statement from every command, on by default: applications without permissions would only see noise.

## Added after 1.0.0-preview.3: feature switches

`[RequireFeature]` follows the same rules. `IFeatureSwitches` is an interface of our own with one asynchronous method, so the package needs no feature management library, and one can be put behind it. A missing behavior is a warning and not an error, because a feature switch is not a protection. The failure is `Unavailable` with the code `feature.off`: the same request may work later.
