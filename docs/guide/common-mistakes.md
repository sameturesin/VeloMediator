# Common mistakes

| You see | Reason | Do this |
|---|---|---|
| `VMED001: No handler for ...` although there is one | The handler is in a project without a module, or for another response type | Look for VMED010 or VMED003 in the same build |
| `No handler is registered for ...` at run time | A module was not added, and the warning VMED011 was ignored | `m.AddModule<ThatModule>()` |
| `... was sent from the root service provider` | There is no scope, for example in a timer or in `Program.cs` | [Create one](messages.md#lifetimes) |
| A behavior does not run | Its constraint excludes the message, or `AddBehavior` is missing | Look at the [message map](observing.md#message-map) |
| `Unable to resolve service for type ...` | A dependency of the handler is not registered | Register it. Use `ValidateOnBuild` to find it at startup |
| `A second operation was started on this context` | A `DbContext` is used by two tasks of your own, for example with `Task.WhenAll` | Await one after the other, or use the `Parallel` strategy, which creates scopes |
| A background handler does not see new rows | It runs in a scope of its own, perhaps before the publisher has saved | Publish after `SaveChanges` |
| The same validation runs twice | A handler sends another request ([VMED015](../diagnostics/VMED015.md)) | Share a class, not a request |
| The application does not stop at once | The queue of `Background` notifications is finished first | Shorten `ShutdownTimeout` |
| A Minimal API treats a message parameter as a service | The same type is also registered as a service | Do not register messages, or mark the parameter with `[FromBody]` |
