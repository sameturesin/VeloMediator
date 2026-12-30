# VeloMediator.AspNetCore

Connects [VeloMediator](https://www.nuget.org/packages/VeloMediator), a source-generated mediator for .NET, with ASP.NET Core. It turns the failure of a request into a ProblemDetails response (RFC 9457).

```shell
dotnet add package VeloMediator.AspNetCore
```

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

Your result type implements `IHasFailure`. The kind of the failure decides the status: 400, 401, 403, 404, 409, 500 or 503.

The user and the permissions can come from the sign-in:

```csharp
builder.Services.AddHttpRequestUser(o => o.GroupIdClaim = "tenant");
builder.Services.AddClaimPermissions();   // or AddPolicyPermissions()
```

[Guide for ASP.NET Core](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/aspnetcore.md)

[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Repository](https://github.com/sameturesin/VeloMediator) ·
[Changelog](https://github.com/sameturesin/VeloMediator/blob/main/CHANGELOG.md)

Apache-2.0
