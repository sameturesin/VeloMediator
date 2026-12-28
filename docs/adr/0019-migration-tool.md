# ADR 0019: Migration tool

Status: accepted, implemented after Stage 5

## Decision

- **A command line tool, not a code fix.** Moving one handler alone leaves a solution that does not compile. The tool changes messages, handlers, registrations and project files together.
- **It reads syntax only.** It parses the files of the solution with Roslyn and does not load the projects. So it works without a restore and without MSBuild, and also when the solution does not build. The price is that it recognizes types by their names; the compiler finds what it misses.
- **Edits, not new files.** Only the changed characters are replaced. Formatting, comments and line ends stay, and the diff is small enough to read.
- **It shows first and writes on request.** `--write` refuses a folder with uncommitted changes, so Git can always undo it.
- **The behavior stays the same.** `IRequest` stays `IRequest`; commands and queries are an option. Pre- and post-processors become behaviors in the order in which MediatR 12.5.0 ran them, which was observed by running it.
- **What is not certain is reported, not guessed.** Each note has a file and a line. In registration code a `TODO VeloMediator` comment stays.
- **Encodings stay.** A file that is not valid UTF-8 is read and written as Latin-1, which keeps every byte that is not changed.
- A separate package, `VeloMediator.Migration`. An application never references it.

## Checked

- Each example in the tests is compiled twice: before with MediatR 12.5.0, after with VeloMediator, its generator and its analyzer.
- `build/check-package.sh` installs the tool from its package, moves a small application, and compares the output of both versions.
- Once, on 2026-12-28, outside of CI: an application generated from Clean.Architecture.Solution.Template 9.0.12 (MIT, uses MediatR 12.4.1), set to `net10.0`. The tool changed or added 29 files, nothing was edited by hand after it, and the 34 unit and functional tests of the application passed before and after.

## Not checked

Visual Basic is not supported. No large production solution was moved yet.
