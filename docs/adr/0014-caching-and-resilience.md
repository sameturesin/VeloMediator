# ADR 0014: How caching and retries stay correct

Status: accepted, implemented in Stage 4

## Caching

- `HybridCache` joins callers that ask for the same key. It would continue a handler after its caller has left, on a `DbContext` that is already disposed. So the cache gets no cancellation token. The handler runs with the token of the caller that started it, and that caller waits until it has ended. The others can leave at any time. If the first caller cancels, one of the others runs the handler again.
- A failure must not be stored, but the callers that wait should get it. The factory throws a private exception that carries the response, and the behavior catches it.
- The key is the full type name, the scope, the length of the user or group id, the id, and the key of the message. The length prevents that two different pairs form the same text.
- Without a user or group id there is no caching for this call. One entry shared by all anonymous users would be a guess.
- The stored type is a public wrapper that is marked as immutable, so the memory holds the object and not a copy. It is public because serializers and JSON contexts must be able to name it.
- Making tags invalid after a command uses no cancellation token, and an error there is only logged: the command has already happened.

Observed with version 10.0.0: `HybridCache` serializes each response even without a distributed cache, and it ignores a plain `MemoryDistributedCache`. With native AOT it therefore needs a JSON context. A native program with all behaviors was built and run once by hand.

## Resilience

- Only queries are repeated by default.
- The time limit is outside the retries, so it is the limit that the caller sees.
- Polly gets no telemetry from us, because its events contain the result. A pipeline of the application, which may have telemetry, is called in the form without a result.
- The pipelines live in the options object, one set for each service provider. Nothing is static.
- Added on 2026-12-30 for stream queries, `StreamTimeoutBehavior`: the limit is for each wait for an item. A limit for the whole stream would punish a slow reader, such as a download. A stream is not repeated, because the caller already has items; `[Resilience]` with retries or a pipeline on a stream query is an exception and not ignored.

## Circuit breaker (added on 2026-12-30)

- The counting is done by the circuit breaker of Polly, which the package already has. No new dependency.
- The attribute names what the handler depends on, and not the request, because several requests use one service. The settings are in the options and not in the attribute: two requests with the same name could otherwise contradict each other.
- The behavior belongs outside `ResilienceBehavior`. Inside it, a time limit arrives as a cancellation, which cannot be told apart from a caller that has left, and slow services are the main reason for a circuit breaker.
- Polly takes everything that is not a counted error for a success. A canceled test request would close the circuit, so in the half-open state a cancellation counts as failed.
- A handler can send another request of the same circuit. As the test request it would be refused by its own circuit, which then never closes. So the inner request is not counted. An `AsyncLocal` in the options object remembers the circuits of the current request; only requests with the attribute pay for it.
- `BrokenCircuitException` becomes a failure only if the handler has not started. One from an `HttpClient` inside the handler passes through and counts.
- There is no version for stream queries. When a stream counts as successful is not clear: at its first item, or at its end, which for a live stream never comes.
