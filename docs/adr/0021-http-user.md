# ADR 0021: The user of a web request

Status: accepted

## Context

Every web application wrote the same `IRequestUser` and `IPermissionChecker` over `HttpContext`. This code decides about access, so small differences matter.

## Decision

- `AddHttpRequestUser`, `AddClaimPermissions` and `AddPolicyPermissions` in `VeloMediator.AspNetCore`. Three methods, because many applications have claims for the user but keep permissions elsewhere.
- `IPermissionChecker` moved to `VeloMediator.Abstractions`, as `IRequestUser` did before. Otherwise the package would need `VeloMediator.Behaviors` and with it FluentValidation. The old assembly forwards the types.
- **Only identities that are signed in count.** A `ClaimsPrincipal` may contain others, and their claims prove nothing. The policy checker passes the whole user on, because the policies of ASP.NET Core decide about that themselves.
- **A signed-in user without an identifier is an exception.** Null would mean "nobody", and all such users would share their idempotency keys and so the stored answers.
- No group by default. A wrong guess would show the cached data of one tenant to another.
- Registrations of the application win.

## Not done

A claim with several permissions separated by spaces is not split. A policy can do that.
