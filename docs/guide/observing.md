# Traces, metrics and the message map

## Traces and metrics

They are built in. Tell OpenTelemetry the name:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource("VeloMediator"))
    .WithMetrics(m => m.AddMeter("VeloMediator"));
```

| Activity | When |
|---|---|
| `Send PlaceOrder` | from the call until the response |
| `Stream ExportOrders` | from the first item until the reader stops, so the work of the reader is included |
| `Publish OrderPlaced` | until `Publish` returns |
| `Handle OrderPlaced` | each background handler, in the trace of its publisher |
| `Deliver OrderConfirmed` | each handler of an [outbox](efcore.md) message with its transaction, in the trace of the command |

The histogram `velomediator.message.duration` measures the same in seconds.

| Tag | Example |
|---|---|
| `velomediator.message.type` | `Shop.PlaceOrder` |
| `velomediator.message.kind` | `command`, `query`, `request`, `stream`, `notification` |
| `velomediator.failure.kind` | `validation`, `not_found`: a [failure](behaviors.md) that was returned without an exception, or a `RequestFailedException` (since 1.0.0-preview.4) |
| `error.type` | the type of the exception, or `canceled` in the metric when the caller canceled |

- Without a listener nothing is created and nothing is allocated.
- The **content of a message and the text of an exception are never recorded**. Both may contain personal data.
- A cancellation by the caller is not marked as an error.
- A failed result is seen if your result type implements `IHasFailure`. Only its kind is recorded. `unexpected` and `unavailable` mark the activity as an error; the other kinds, such as `validation`, do not, because nothing is broken then.

The worker of the [outbox](efcore.md#watching-it) also reports what it has not delivered.

## Message map

Who handles what, which behaviors run, and what happens next? Let the build write it down:

```xml
<!-- Directory.Build.props, so that all projects take part -->
<PropertyGroup>
  <VeloMediatorMessageMap>true</VeloMediatorMessageMap>
</PropertyGroup>
```

Each project that calls `AddMediator` gets a `message-map.md` and a `message-map.json` ([example](../../samples/ModularSample/App/message-map.md)). Commit them, and a pull request shows how the flow of messages changes. `VeloMediatorMessageMapFolder` chooses another folder.

The column "Publishes" comes from the `Publish` calls inside the handlers, not from classes that they use.

## From the message to its handler

Declare a message `partial`, and its documentation in the editor contains a link to the handler:

```csharp
public sealed partial record PlaceOrder(string Product) : ICommand<int>;
```

Next: [testing](testing.md)
