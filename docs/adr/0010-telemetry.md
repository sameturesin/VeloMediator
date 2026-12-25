# ADR 0010: Telemetry

Status: accepted, implemented in Stage 3

## Decision

- One `ActivitySource` and one `Meter`, both named `VeloMediator`, and one histogram, `velomediator.message.duration`, in seconds. They are part of the core, not of a behavior, so that streams and background work are measured correctly.
- Without a listener, a send reads two fields and continues on the normal path. A test guards that this allocates nothing.
- Recorded are the type name and kind of the message and the type of an exception. The message, the response and the **text of the exception are never recorded**: they may contain personal data.
- A cancellation by the caller has the tag `velomediator.canceled` and is not an error.
- A background handler belongs to the trace of its publisher.

## Consequences

The source and the meter are static, as .NET intends. This does not break the rule of ADR 0005, because they hold nothing of a provider. Two hosts in one process report under the same name.

A `Result` that contains a failure counts as handled. The core does not know the result types of applications.
