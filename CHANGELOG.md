# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## Unreleased

### Added
- Activity `Deliver ...` for each delivery of an outbox message, around the handler and its transaction

### Fixed
- An outbox message that came from the handler of another outbox message started a new trace instead of continuing the first one

## 1.0.0-preview.1 - 2026-12-28

The first preview. Everything is new:

### Added
- Commands, queries and requests with handlers found at compile time; modules for solutions with several projects
- Pipeline behaviors for requests, notifications and streams, selected by their constraints
- Notifications with four strategies: sequential, continue on error, parallel, background
- Streams
- Failures without exceptions for your own result type
- Diagnostics VMED001 to VMED035 in English and Turkish, with code fixes for three of them
- Traces and metrics under the name `VeloMediator`
- Opt-in interceptors for `Send` and `Publish`
- Opt-in message map as Markdown and JSON
- `VeloMediator.Behaviors`: logging, FluentValidation, authorization, audit, caching with HybridCache, timeouts and retries
- `VeloMediator.AspNetCore`: failures as ProblemDetails for minimal APIs, controllers and unhandled exceptions
- `VeloMediator.EntityFrameworkCore`: one transaction for each command, domain events, outbox and inbox, idempotent commands
- `VeloMediator.Testing`: fake mediator, message recorder, scope helpers
- `VeloMediator.Templates`: `velo-module`, `velo-command`, `velo-query`, `velo-notification`
- `VeloMediator.Migration`: a command line tool that rewrites a MediatR 12 solution
