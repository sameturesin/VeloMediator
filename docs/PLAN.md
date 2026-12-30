# Plan

Mark items when they are done, so that a new session can continue from here. Rules: `CLAUDE.md`. Decisions: `docs/adr`.

**Now: the owner approved `1.0.0-preview.4` on 2026-12-30.** On nuget.org since 2026-12-29: `1.0.0-preview.3`. New in preview.4: sign-in helpers, delayed outbox messages, outbox status and metrics, delivery on demand, kind of failure in telemetry (ADR 0020, 0021; approved by the owner on 2026-12-30). Also approved that day and built: two corrections of the cache (ADR 0022), user and order of outbox messages (ADR 0023), generic handlers (ADR 0024), feature switches (ADR 0013). Approved later that day and built: warnings for changed stored messages (ADR 0025), recurring commands (ADR 0026), an audit table (ADR 0027), logging and time limits for stream queries (ADR 0014), and the package `VeloMediator.AI` (ADR 0028). It needs a migration of the outbox table. The measurements are done (`docs/benchmarks/preview-4.md`): the core is as fast as before, an outbox message costs a little more. All stages and the migration tool are done. Next is feedback from a real project, before a stable version. The owner approved Stage 5 on 2026-12-28. Results: `docs/quality.md`, `docs/benchmarks/preview-4.md`. Before a stable version, the owner completes the rest of `docs/YAYIN-ONCESI.md`.

A stage is done when the build has no warnings, all tests pass, and the documents are current. Every stage ends with a short report: what is done, what was verified with command output, what could not be verified, what is next.

## Stage 0: discovery and plan
- [x] Versions and licenses checked against nuget.org (ADR 0008)
- [x] Prototypes: modules, behavior closing, chain, routing, isolation (ADR 0001 to 0005)
- [x] Measurements (`docs/benchmarks/stage-0.md`)
- [x] Public API draft, plan, pre-release checklist
- [x] Owner approval (2026-12-25)

## Stage 1: core in one project
- [x] Solution, central package management, analyzers, `PublicApiAnalyzers`, SourceLink, deterministic build
- [x] CI: build and tests on `net10.0` and `net11.0`
- [x] `VeloMediator.Abstractions`; request, command, query
- [x] Runtime and generator for a single project; `Send(object)`
- [x] `VMED` errors: no handler, several handlers, wrong response type, and VMED004 to VMED009
- [x] Measurements against Mediator and MediatR (`docs/benchmarks/stage-1.md`)
- [x] README with explanations, examples and measured numbers

Accepted when: 0 B allocated for a singleton, synchronous send with 0, 3 and 6 behaviors, kept by a test; generator snapshot tests; a test proves that an unrelated edit does not produce output again; the core sample runs with native AOT.

## Stage 2: modules, behaviors, diagnostics
- [x] Manifest, `AddModule`, `[ModuleBehavior]`, behaviors with other shapes
- [x] Failure contract (ADR 0007)
- [x] Diagnostics VMED001 to VMED020, each with English and Turkish text, a page, positive and negative tests; code fixes for VMED006, VMED011 and VMED017
- [x] Sample with three modules, checked in CI on native AOT

Accepted when: a three-module sample with internal handlers runs on JIT and AOT; no behavior is skipped silently in any tested combination; concurrency, cancellation and constructor failure tests pass.

## Stage 3: v1.0
- [x] Diagnostics about notifications: published request, sent notification, notification without a listener
- [x] Notifications with all strategies, streams, behaviors for both (ADR 0006)
- [x] `dotnet new` templates for a module, a command and a query
- [x] Telemetry without allocation when nobody listens
- [x] Message map, `see cref` documentation on partial messages
- [x] `VeloMediator.Testing`
- [x] Opt-in interceptor for `Send` (ADR 0004)
- [x] Full benchmark matrix of the brief, memory targets guarded in CI
- [x] Documentation in English and Turkish, migration guide, sample API. The README is as complete as that of established mediator libraries, in our own words, and shows only measured numbers
- [x] Package metadata, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `CONTRIBUTING.md`, templates, SBOM, release workflow with trusted publishing, prefix reservation text
- [x] Packages tried from a local feed in an empty project

Accepted when: core line coverage is at least 90 %, the mutation score is measured and its survivors reviewed, performance results are published as measured. **Stop for approval.**

## Stage 4: v1.1, ready-made behaviors
- [x] Logging, validation, authorization, caching, resilience (ADR 0013, 0014)
- [x] Audit behavior: which command, who, when and with what outcome; never the content
- [x] `VeloMediator.AspNetCore`: a `Failure` as a ProblemDetails response (ADR 0015)
- [x] Owner approval (2026-12-25)

Accepted when: a missing cache scope is a compile error; commands are not retried unless asked; message content never reaches logs. **Stop for approval.**

## Stage 5: v1.2, EF Core
- [x] Transaction, domain events (ADR 0016), outbox, inbox, stable message names (ADR 0017), idempotency (ADR 0018)
- [x] Diagnostics VMED032 to VMED035
- [x] Guide in English and Turkish, sample, the package tried from a local feed
- [x] Owner approval (2026-12-28)

Accepted when: tests on real SQL Server and PostgreSQL cover a crash before and after commit, two outbox workers, simultaneous use of one idempotency key, and retry with `EnableRetryOnFailure`. **Stop for approval.**

## Right after v1.0
- [x] Migration helper: finds MediatR handler and behavior signatures and rewrites them (ADR 0019)

## Release names
The trusted publishing policy on nuget.org uses these values, so the release automation must use exactly the same: workflow `.github/workflows/publish.yml`, GitHub environment `nuget` with manual approval, repository `sameturesin/VeloMediator`, package owner `sameturesin`, package pattern `VeloMediator*`.

## Known risks
| Risk | Answer |
|---|---|
| A singleton send without behaviors is about 3 ns slower than with Mediator when the compiler does not know the message type | Interceptors, on in optimized builds, cover all other calls (ADR 0004). Published in the README |
| Behavior order in the brief: resilience is outside the transaction, idempotency inside it | Correct for retries, but the retried attempt must start with a clean `ChangeTracker`. Tested in Stage 5 |
| Two hosts reference one module but hide `AddModule` in a helper assembly | The warning can be suppressed; see ADR 0001 |
| "Step into" skips generated code | The attributes are in place and stack traces are short; only a real debugger session can confirm stepping. Manual check by the owner, still open |
