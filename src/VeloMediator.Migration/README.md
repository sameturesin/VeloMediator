# VeloMediator.Migration

A command line tool that moves a solution from MediatR 12 to [VeloMediator](https://github.com/sameturesin/VeloMediator).

```bash
dotnet tool install --global VeloMediator.Migration --prerelease
cd MySolution
velomediator-migrate            # shows what would change, writes nothing
velomediator-migrate --write    # changes the files
```

`--write` needs a Git repository without uncommitted changes, so that `git diff` shows exactly what the tool did, and Git can take it back.

## What it changes

- Messages, handlers, notification handlers, stream handlers and pipeline behaviors, with their `Handle` methods.
- Pre- and post-processors: they become behaviors.
- `AddMediatR(...)`: it becomes `AddMediator(...)`, with a `[MediatorModule]` class for each project that has handlers.
- Calls of `Send` and `Publish` whose task is stored or returned.
- Package references, central package versions and global usings.

Formatting and comments stay as they are.

## What it leaves to you

Exception handlers, exception actions, an own notification publisher and an own implementation of `IMediator` have no counterpart. The tool lists each of them with file and line. Razor files get new `@using` and `@inject` directives only. In registration code it leaves a `TODO VeloMediator` comment.

The tool reads the text of your code and does not compile it. Build the solution after it and run your tests.

| Option | |
|---|---|
| `--write` | Changes the files |
| `--commands-and-queries` | `IRequest` becomes `ICommand` or `IQuery` when the name of the message ends with `Command` or `Query` |
| `--force` | Writes without looking at Git |

[The whole guide](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/migrating-from-mediatr.md) · [A sample application, with a program before and after the migration](https://github.com/sameturesin/VeloMediator-CleanArchitecture)

MediatR is a project of its own authors. This tool is not affiliated with it and contains none of its code.
