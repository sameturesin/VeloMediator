# ASP.NET Core: hatalar ve oturum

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

## İsteği kim gönderiyor?

Denetim kaydı, önbellek ve idempotency bir `IRequestUser`, `[RequirePermission]` ise bir `IPermissionChecker` ister. İkisi de ASP.NET Core oturumundan gelebilir (1.0.0-preview.4 ve sonrası):

```csharp
builder.Services.AddHttpRequestUser(o => o.GroupIdClaim = "tenant");
builder.Services.AddClaimPermissions();   // veya AddPolicyPermissions()
```

| Metot | Ne yapar |
|---|---|
| `AddHttpRequestUser` | `UserId`, `NameIdentifier` veya `sub` claim'idir. Başkası için `UserIdClaims` listesini değiştirin. `GroupIdClaim` seçilmedikçe `GroupId` null'dır |
| `AddClaimPermissions` | `[RequirePermission("orders.cancel")]` iznini, `permission` = `orders.cancel` claim'i olan kullanıcıya verir. Başka claim tipi: `AddClaimPermissions("scope")` |
| `AddPolicyPermissions` | Ad, bir yetki policy'sidir. İstek policy'ye resource olarak verilir; `AuthorizationHandler` içeriğe bakabilir |

- Yalnız oturum açmış kimliğin claim'leri sayılır.
- **Oturumu açık ama kimlik numarası olmayan kullanıcı istisnaya yol açar**, "kimse yok" sayılmaz. Yoksa birkaç kullanıcı idempotency anahtarlarını paylaşırdı. Ad veya e-posta değil, hiç değişmeyen bir claim seçin.
- Web isteği dışında, örneğin outbox handler'ında, kullanıcı yoktur.
- Kendi sınıfınızı önce kaydederseniz o geçerli olur.
- Her izin ayrı bir claim olmalıdır. Bazı `scope` claim'lerindeki gibi boşlukla ayrılmış tek değer eşleşmez.

[Clean Architecture örneği](../../samples/CleanArchitecture) bu paketi ve [hazır behavior'ların](hazir-behaviorlar.md) çoğunu kullanır.

Sonraki: [bildirimler](bildirimler.md)
