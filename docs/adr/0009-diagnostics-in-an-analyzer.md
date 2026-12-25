# ADR 0009: Diagnostics come from an analyzer, not from the generator

Status: accepted, implemented in Stage 1

## Problem

A generator can report diagnostics itself. A diagnostic needs a source location, and a location changes with every edit above it. A generator that keeps locations in its model therefore runs again on almost every key press.

## Decision

- The generator only writes code. Its models contain text and flags, no locations and no Roslyn symbols. Input it cannot use is left out silently.
- A separate `DiagnosticAnalyzer` in the same assembly reports every `VMED` error. Both use the same discovery code, so they agree on what is valid.
- The messages are resources with a Turkish satellite assembly, and each code links to a page in `docs/diagnostics`.

## Consequences

- A test proves that an unrelated edit does not write the output again.
- Users can configure severity in `.editorconfig` as with any analyzer.
- If someone turns an error off, the generator still leaves the invalid handler out, and sending that message throws at run time with an explanation.

## Code fixes (Stage 2)

Three problems have one obvious solution and get a code fix: a module that is not `partial`, a module that is not added, and a token that is not passed on. They are in an assembly of their own, because the compiler does not load the workspace assemblies that code fixes need.

Rules that need the whole project, such as a circle of sends, run at the end of a compilation. Editors show those after a build.
