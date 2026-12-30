# ASP.NET Core: failures and the signed-in user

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

## Who sends the request?

Audit, caching and idempotency need an `IRequestUser`, and `[RequirePermission]` needs an `IPermissionChecker`. Both can come from the sign-in of ASP.NET Core (since 1.0.0-preview.4):

```csharp
builder.Services.AddHttpRequestUser(o => o.GroupIdClaim = "tenant");
builder.Services.AddClaimPermissions();   // or AddPolicyPermissions()
```

| Method | What it does |
|---|---|
| `AddHttpRequestUser` | `UserId` is the claim `NameIdentifier`, or `sub`. Change the list `UserIdClaims` for another one. `GroupId` is null until you choose `GroupIdClaim` |
| `AddClaimPermissions` | Grants `[RequirePermission("orders.cancel")]` to a user with the claim `permission` = `orders.cancel`. Another claim type: `AddClaimPermissions("scope")` |
| `AddPolicyPermissions` | The name is an authorization policy. The request is its resource, so an `AuthorizationHandler` can look at the content |

- Only claims of an identity that is signed in count.
- **A user who is signed in but has no identifier is an exception**, not nobody. Otherwise several users would share their idempotency keys. Choose a claim that never changes, not a name or a mail address.
- Outside of a web request, for example in an outbox handler, there is no user.
- Your own class wins if you register it first.
- Each permission needs a claim of its own. A single claim with several values separated by spaces, as in some `scope` claims, does not match.

[The Clean Architecture sample](../../samples/CleanArchitecture) uses this package and most of the [ready-made behaviors](ready-made-behaviors.md).

Next: [notifications](notifications.md)
