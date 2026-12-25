# ASP.NET Core'da hatalar

```shell
dotnet add package VeloMediator.AspNetCore --prerelease
```

Bir `Failure` değerini ProblemDetails yanıtına (RFC 9457) çevirir. Sonuç tipiniz `IHasFailure` uygulamalıdır.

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

İkisi de aynı yanıtı verir:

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

| Tür | Durum kodu |
|---|---:|
| `Validation` | 400 |
| `Unauthorized` | 401 |
| `Forbidden` | 403 |
| `NotFound` | 404 |
| `Conflict` | 409 |
| `Unavailable` | 503 |
| `Unexpected` | 500 |

- `code`, hatanın değişmeyen kodudur. Programlar metne değil buna bakmalıdır.
- Hatanın mesajı istemciye gider. İstemcinin görmemesi gereken bir şey yazmayın.
- `AddMediatorProblemDetails`, `RequestFailedException` için de bu yanıtı üretir. Bu istisna, yanıt tipi hata taşıyamayan bir isteği behavior reddettiğinde fırlatılır. Diğer istisnalar metinleri gösterilmeden 500 olarak kalır.
- Başka bir durum kodu için `TypedResults.Problem(failure.ToProblemDetails(422))` kullanın.
- Her yanıta alan eklemek için ASP.NET Core'un `CustomizeProblemDetails` ayarını kullanın.

[Clean Architecture örneği](../../samples/CleanArchitecture) bu paketi ve [hazır behavior'ların](hazir-behaviorlar.md) çoğunu kullanır.

Sonraki: [bildirimler](bildirimler.md)
