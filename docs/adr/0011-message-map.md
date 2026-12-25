# ADR 0011: Message map

Status: accepted, implemented in Stage 3

## Decision

- `<VeloMediatorMessageMap>true</VeloMediatorMessageMap>` writes `message-map.md` and `message-map.json` next to each project that calls `AddMediator`. The files are meant to be committed, so a review shows how the flow of messages changes.
- A generator may not write files. It therefore puts the text into a generated source file as comments, and an MSBuild target of the package copies it out after the compilation. The target runs only when the property is set, and writes only when the text changed.
- What a handler publishes is read from the `Publish` calls in its class. Modules pass it on through their manifest (`MediatorPublishesAttribute`). Calls in other classes are not followed; the guide says so.
- A `partial` message gets documentation with links to its handlers, always, because it costs nothing at run time.

## Considered

An endpoint that shows the map at run time would need reflection data in production, and would show internal names to whoever finds it. A separate tool would have to load the project again.
