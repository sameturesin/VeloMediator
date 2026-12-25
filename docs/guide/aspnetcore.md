# Failures in ASP.NET Core

```shell
dotnet add package VeloMediator.AspNetCore --prerelease
```

It turns a `Failure` into a ProblemDetails response (RFC 9457). Your result type must implement `IHasFailure`.

```csharp
builder.Services.AddMediatorProblemDetails();
app.UseExceptionHandler();

// Minimal API
app.MapGet("/orders/{id:int}", async (int id, ISender sender, CancellationToken ct) =>
    (await sender.Send(new GetOrder(id), ct)).ToHttpResult(r => TypedResults.Ok(r.Value)));

// Controller
[HttpGet("{id:int}")]
public async Task<ActionResult<OrderDto>> Get(int id, CancellationToken ct)
    => (await sender.Send(new GetOrder(id), ct)).ToActionResult(r => Ok(r.Value));
```

Both give the same answer:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "detail": "The request is not valid.",
  "code": "validation",
  "errors": { "Product": ["Choose a product."] },
  "traceId": "00-7ea8f0e8a490294407d2732a23b51683-2303588647277c0d-00"
}
```

| Kind | Status |
|---|---:|
| `Validation` | 400 |
| `Unauthorized` | 401 |
| `Forbidden` | 403 |
| `NotFound` | 404 |
| `Conflict` | 409 |
| `Unavailable` | 503 |
| `Unexpected` | 500 |

- `code` is the stable code of the failure. Programs should look at it, not at the text.
- The message of a failure is sent to the client. Do not put anything into it that the client must not see.
- `AddMediatorProblemDetails` also answers a `RequestFailedException` this way. It is thrown when a behavior refuses a request whose response type cannot hold a failure. Other exceptions stay status 500 without their text.
- For another status, use `TypedResults.Problem(failure.ToProblemDetails(422))`.
- To add fields to every answer, use `CustomizeProblemDetails` of ASP.NET Core.

[The Clean Architecture sample](../../samples/CleanArchitecture) uses this package and most of the [ready-made behaviors](ready-made-behaviors.md).

Next: [notifications](notifications.md)
