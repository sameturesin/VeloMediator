# ADR 0028: Queries as tools for AI models

Status: accepted. The owner approved the new package and its dependency on 2026-12-30.

## Context

An application with a chat needs functions that a model can call. Queries have a name, typed input, one handler, and rules for permissions, so they are nearly such functions already. But a model is a caller that can be talked into things: text that it reads may contain instructions (prompt injection).

## Decision

- **A package of its own**, `VeloMediator.AI`, on `Microsoft.Extensions.AI.Abstractions` 10.0.0 (MIT). Its `AIFunction` is understood by the chat clients of Microsoft.Extensions.AI and by the C# SDK of the Model Context Protocol, so neither is a dependency.
- **Nothing is offered unless asked for:** `[AITool("...")]` on the query. The attribute is in `VeloMediator.Abstractions`, so that a contracts project needs no further package.
- **Queries only** (VMED041), and only with `[RequirePermission]` or `[AllowEveryone]` (VMED042). Both are errors. The second one is checked when the tools are created as well, for projects without the analyzer.
- **Each call is a normal `Send`** in the scope of the user, with all behaviors. A tool can do nothing that the user could not do.
- **The scope of the caller comes first.** Tools from the provider of a scope run there, because a chat client that lives as long as the application passes the root provider. Tools from the root provider run in the scope that comes with the call.
- **Arguments are read strictly:** unknown, repeated and missing ones are refused. Only properties that can be set are in the schema, so a computed cache key is not.
- **Wrong arguments and failures are answers,** `{"error":{"code":...,"message":...}}`, so that the model can correct itself. Other exceptions are thrown. The chat client decides what the model hears, and by default that is not their text.

**Rejected:** commands with a confirmation, because the confirmation belongs to the user interface, and a library that only offers "ask first" as an option will be used without it. A schema for the response, because an error has another form.

## Not solved here

- A property that names the user, such as `GetOrders(int UserId)`, is filled by the model. The handler or the permission checker must compare it with the signed-in user.
- What a query returns is sent to the provider of the model.
- A long response fills the context of the model. The query must set the limit.
