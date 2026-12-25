# VMED009: Behavior has an unsupported shape

For each request, the generator works out the type arguments of the behavior from the request and its response. That needs one interface that mentions every type parameter.

```csharp
public sealed class Logging<TRequest, TResponse, TLogger> : IPipelineBehavior<TRequest, TResponse> /* ... */; // VMED009: what is TLogger?
```

## How to fix it

These shapes work:

```csharp
class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>              // every request
class Mapping<TRequest, TValue> : IPipelineBehavior<TRequest, Result<TValue>>            // responses of one form
class NoResponse<TRequest> : IPipelineBehavior<TRequest, Unit>                           // one response
class PlaceOrderCheck : IPipelineBehavior<PlaceOrder, int>                               // one request: typeof(PlaceOrderCheck)
```
