# Hazır behavior'lar

```shell
dotnet add package VeloMediator.Behaviors
```

Yalnız gerekenleri ekleyin. İlk eklenen en dıştadır ve çoğu uygulama için doğru sıra şudur:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))        // hepsini görür, diğerlerinin reddettiklerini de
    .AddBehavior(typeof(AuditBehavior<,>))          // yalnız komutlar
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(AuthorizationBehavior<,>))  // önbellekten önce; yoksa saklanan yanıt izni atlar
    .AddBehavior(typeof(FeatureBehavior<,>))        // önbellekten önce; yoksa kapalı özellik saklanan yanıtı döner
    .AddBehavior(typeof(CachingBehavior<,>))        // sorgular; komutlar saklananı geçersiz kılar
    .AddBehavior(typeof(CircuitBreakerBehavior<,>)) // önbellekten sonra, çünkü o yine yanıt verebilir; süre sınırından önce
    .AddBehavior(typeof(ResilienceBehavior<,>)));   // handler'a en yakın olan
```

Mesajların üzerindeki öznitelikler `VeloMediator.Abstractions` içindedir; yalnız mesaj içeren projeye başka paket gerekmez. Behavior'ı eklenmemiş bir izin özniteliği derleme hatasıdır ([VMED025](../diagnostics/VMED025.md)), diğerleri uyarı verir ([VMED026](../diagnostics/VMED026.md)).

Sonuç tipiniz `IFailureResult<TSelf>` yanında `IHasFailure` da uygulamalıdır; behavior'lar hatayı böyle görür. Unutursanız derleyici hatırlatır ([VMED031](../diagnostics/VMED031.md)).

## Log

Her isteğin adını, süresini ve sonucunu yazar. Mesajın içeriği ile hata ve istisna metinleri asla yazılmaz, çünkü çoğu zaman kullanıcının yazdığını tekrar ederler.

| Sonuç | Seviye |
|---|---|
| Başarılı ya da çağıran iptal etti | Information |
| Sınırdan yavaş | Warning |
| `Unavailable` veya `Unexpected` türünde başarısız | Warning |
| Başka türde başarısız, örneğin geçersiz istek | Information |
| İstisna fırlattı | Error |

```csharp
builder.Services.Configure<RequestLoggingOptions>(o => o.SlowThreshold = TimeSpan.FromMilliseconds(500)); // varsayılan: 1 saniye
```

Behavior istisnanın kendisini loglamaz. Onu yakalayan loglar, örneğin ASP.NET Core. Stream sorguları için [`StreamLoggingBehavior<,>`](stream.md#log-ve-süre-sınırı) vardır.

## Doğrulama

İsteğin bütün [FluentValidation](https://docs.fluentvalidation.net) doğrulayıcılarını sırayla çalıştırır; aynı `DbContext`'i kullanabilecekleri için paralel çalıştırmaz. Doğrulayıcısı olmayan istek geçerlidir. İsteği yalnız `Error` önemindeki kurallar durdurur.

```csharp
internal sealed class PlaceOrderValidator : AbstractValidator<PlaceOrder>
{
    public PlaceOrderValidator() => RuleFor(o => o.Product).NotEmpty();
}

builder.Services.AddScoped<IValidator<PlaceOrder>, PlaceOrderValidator>();
```

Oluşan hatanın türü `Validation`, kodu `validation` olur; her sorun için bir ayrıntı taşır.

## Yetki

İzni mesaj söyler, kararı bir `IPermissionChecker` verir:

```csharp
[RequirePermission("orders.cancel")] // birden çok yazılırsa hepsi gerekir
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>;
```

`VeloMediator.AspNetCore` paketinde iki hazır denetleyici var: [biri claim, biri policy için](aspnetcore.md#isteği-kim-gönderiyor) (1.0.0-preview.4 ve sonrası). İzinler başka bir yerden geliyorsa kendiniz yazın:

```csharp
internal sealed class StoredPermissions(IRequestUser user, PermissionStore store) : IPermissionChecker
{
    public async ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
        => user.UserId is not { } id ? PermissionResult.NotSignedIn
            : await store.Has(id, permission, cancellationToken) ? PermissionResult.Granted
            : PermissionResult.Denied;
}

builder.Services.AddScoped<IPermissionChecker, StoredPermissions>();
```

Denetleyici isteği de aldığı için "bu sipariş bu kullanıcının mı" sorusunu yanıtlayabilir. Stream sorguları için `StreamAuthorizationBehavior<,>` ekleyin.

Her komutun kimin kullanabileceğini söylemesini istiyorsanız [VMED030](../diagnostics/VMED030.md) uyarısını açın. `[RequirePermission]` veya `[AllowEveryone]` taşımayan komut bildirilir.

## Özellik açma ve kapama

Bir isteği uygulama çalışırken kapatır (1.0.0-preview.4 ve sonrası): henüz herkese açılmayan yeni bir özellik veya sorun çıkaran bir özellik için.

```csharp
[RequireFeature("invoices.export")]
public sealed record ExportInvoices(int Year) : IQuery<Result<Report>>;

// Anahtarların nerede durduğu size kalmış: yapılandırma, bir tablo veya bir özellik yönetimi kütüphanesi.
internal sealed class FeaturesFromConfiguration(IConfiguration configuration) : IFeatureSwitches
{
    public ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken) => new(configuration.GetValue($"Features:{feature}", defaultValue: false));
}

builder.Services.AddSingleton<IFeatureSwitches, FeaturesFromConfiguration>();
```

- Özellik kapalıyken istek `Unavailable` türünde ve `feature.off` koduyla başarısız olur. ASP.NET Core'da bu 503 demektir.
- Birden çok öznitelik varsa hepsi açık olmalıdır. Servisinizin tanımadığı ad için kararı siz verirsiniz; güvenli yanıt "kapalı"dır.
- Sorguyu tekrarlayacak olan `ResilienceBehavior`'dan ve `CachingBehavior`'dan önce ekleyin. Stream sorguları için `StreamFeatureBehavior<,>` vardır.
- Bu bir izin değildir. Çağıranın bir işi yapıp yapamayacağı `[RequirePermission]` konusudur.

## Denetim kaydı

Hangi komut çalıştı, kim gönderdi, ne zaman, ne kadar sürdü ve nasıl bitti. İçerik kayda asla girmez. Sorgular kaydedilmez.

EF Core kullanıyorsanız tablo hazırdır (1.0.0-preview.4 ve sonrası, `VeloMediator.EntityFrameworkCore` içinde, bütün ilişkisel sağlayıcılarla):

```csharp
builder.Services.AddAuditWriter<ShopDb>();                                                  // ve AddBehavior(typeof(AuditBehavior<,>))

protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddAuditTable(); // sonra bir migration

var failed = await db.Set<AuditTableEntry>()
    .Where(e => e.UserId == user && e.Outcome == AuditOutcome.Failed)
    .OrderByDescending(e => e.StartedAt).Take(50).ToListAsync(cancellationToken);
```

- Her kayıt, komuttan sonra tek başına yazılır. Böylece transaction'ı geri alınan reddedilmiş ve başarısız komutlar da kaydedilir.
- **Süreç commit ile kayıt arasında ölürse kayıt oluşmaz.** Her değişikliği kanıtlamanız gerekiyorsa komutun transaction'ında ayrıca bir geçmiş yazın, örneğin bir domain event handler'ında.
- `AddMediatorDatabase` içinde `o.KeepAudit = TimeSpan.FromDays(365)` gibi bir süre vermedikçe hiçbir şey silinmez. Verirseniz temizliği outbox worker'ı yapar.

Kayıtları başka yere yazmak için bir `IAuditWriter` yazın:

```csharp
internal sealed class AuditTable(IDbContextFactory<AuditDbContext> databases) : IAuditWriter
{
    public async ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        db.Add(new AuditRow { Command = entry.Command, UserId = entry.UserId, StartedAt = entry.StartedAt, Outcome = entry.Outcome, Reason = entry.Reason });
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

- Yukarıdaki gibi ayrı bir `DbContext` kullanın. Handler'ınkini kullanırsanız başarısız bir komutun kaydı, o komutun yarım kalan işini de veritabanına yazabilir.
- Kullanıcının kim olduğunu `IRequestUser` söyler; önbellek de onu kullanır. Web uygulamasında [`AddHttpRequestUser`](aspnetcore.md#isteği-kim-gönderiyor) onu kaydeder, başka yerde bir kez kendiniz yazarsınız.
- Kayıt yazılamazsa komutun sonucu değişmez, çünkü iş olup bitmiştir. Kayıt bu durumda hata loguna düşer.

## Önbellek

Yalnız sorgular, .NET'in [HybridCache](https://learn.microsoft.com/aspnet/core/performance/caching/hybrid) önbelleğinde saklanır: bellekte ve kaydettiyseniz Redis gibi dağıtık bir önbellekte.

```csharp
[Cached(CacheScope.User, ExpirationSeconds = 300, Tags = ["orders"])]
public sealed record GetOrders(int Page) : IQuery<Result<OrderList>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

[InvalidatesCache("orders")]
public sealed record PlaceOrder(string Product) : ICommand<Result<int>>;

builder.Services.AddHybridCache();
```

- **Kapsamın varsayılanı yoktur.** Yalnız `[Cached]` yazarsanız derlenmez. Yanıtın herkes için mi (`Everyone`), bir kullanıcı için mi (`User`), yoksa kiracı veya birim gibi bir grup için mi (`Group`) aynı olduğuna her zaman siz karar verirsiniz.
- Sorgunun tipi ve kullanıcı anahtara kendiliğinden girer, kalanını siz yazarsınız. Unuttuğunuz özellik bildirilir ([VMED028](../diagnostics/VMED028.md)).
- Oturum açılmamışsa veya kullanıcının grubu yoksa sorgu önbelleksiz çalışır.
- Başarısız yanıtlar saklanmaz.
- Aynı anda aynı şeyi soranlar handler'ın tek çalışmasını paylaşır.
- Komut, saklananı yalnız başarılı olursa geçersiz kılar. `order:7` gibi mesaja bağlı etiketler için iki tarafta da `ICacheTags` uygulayın.
- Komutla yapılmayan değişiklikte, örneğin bir bildirim handler'ında, `HybridCache` için eklenen `cache.InvalidateTagsAsync(["orders"], cancellationToken)` metodunu çağırın (1.0.0-preview.4 ve sonrası). HybridCache'in kendi `RemoveByTagAsync` metodu diğer sunuculara ulaşmayabilir.
- **`TransactionBehavior` ile önbellek commit'i bekler**; handler başka bir komut gönderdiğinde de böyledir. O zamana kadar transaction içindeki sorgular önbelleğe uğramaz, böylece geri alınabilecek veri saklanmaz. Başka bir kütüphanenin transaction'ı `ICurrentTransaction` ile katılabilir. Komutun çevresinde transaction'ı kendiniz başlatırsanız önbellek erken temizlenir; commit'inizden sonra `InvalidateTagsAsync` metodunu yeniden çağırın.

Kullanmadan önce bilin:

- **Aldığınız yanıtı değiştirmeyin.** Herkes aynı nesneyi alır. Salt okunur listeli record'lar iyi bir seçimdir.
- **Yanıtlar JSON'a çevrilebilmelidir**; dağıtık önbellek olmasa da böyledir, çünkü HybridCache boyuta bakar. Dağıtık önbellekte JSON'dan geri de okunabilmelidir. Yapıcısı `private` olan sonuç tipine `JsonConverter` gerekir.
- **Birden çok sunucu ve ortak bir dağıtık önbellek varsa** diğer sunucular geçersiz yanıtı en geç 5 saniye içinde bırakır (1.0.0-preview.4 ve sonrası). 1.0.0-preview.3 ve öncesinde bir sunucu, `LocalExpirationSeconds` ne olursa olsun yanıtı süresi dolana kadar kullanabiliyordu.
- **Birden çok sunucu var, dağıtık önbellek yoksa** sunucuların birbirinden haberi olmaz. Eski yanıtı ne kadar kullanabileceklerini `LocalExpirationSeconds`, o yoksa `ExpirationSeconds` belirler.
- **Native AOT** için saklanan tipin JSON bağlamı gerekir:

```csharp
builder.Services.AddKeyedSingleton<JsonSerializerOptions>(typeof(IHybridCacheSerializer<>), CacheJson.Default.Options);

[JsonSerializable(typeof(CachedResponse<Result<OrderList>>))]
internal sealed partial class CacheJson : JsonSerializerContext;
```

## Zaman aşımı ve yeniden deneme

- Her isteğin, yeniden denemeler dahil 30 saniye sınırı vardır. Dolunca istek `Unavailable` türünde ve `timeout` koduyla başarısız olur.
- **Sorgular**, geçici olabilecek bir hatadan sonra en çok 2 kez yeniden denenir: zaman aşımı, kopan bağlantı, sürücünün geçici dediği veritabanı hatası veya `Unavailable` türünde başarısızlık.
- **Komutlar siz istemedikçe yeniden denenmez.** İlk deneme başarılı olmuş, yalnız yanıtı kaybolmuş olabilir.

```csharp
[Resilience(TimeoutSeconds = 5, Retries = 0)]
public sealed record SearchProducts(string Text) : IQuery<Result<ProductList>>;

[Resilience(Retries = 3)] // güvenli: aynı adresi iki kez yazmak bir şey değiştirmez
public sealed record SetAddress(int OrderId, string Address) : ICommand<Result<Unit>>;

[Resilience(Pipeline = "warehouse")] // AddResiliencePipeline ile sizin kaydettiğiniz pipeline
public sealed record ReserveStock(string Product) : ICommand<Result<Unit>>;

builder.Services.Configure<RequestResilienceOptions>(o => o.QueryRetries = 1);
```

Bütün denemeler aynı scope'u, yani aynı `DbContext`'i kullanır. Süre sınırı ancak handler `CancellationToken`'ı ilettiğinde işe yarar ([VMED017](../diagnostics/VMED017.md)). EF Core zaten `EnableRetryOnFailure` ile deniyorsa `QueryRetries` değerini 0 yapın; yoksa denemeler birbiriyle çarpılır. Stream sorguları için [`StreamTimeoutBehavior<,>`](stream.md#log-ve-süre-sınırı) vardır.

## Devre kesici

Bir servis çöktüğünde ona giden her istek süre sınırına kadar bekler, üst üste gelen denemeler de servisin toparlanmasını engeller. Devre kesici (1.1.0 ve sonrası) bunu fark eder ve sonraki istekleri hemen reddeder:

```csharp
[CircuitBreaker("payments")] // handler'ın bağımlı olduğu şeyin adı
public sealed record PayOrder(int OrderId) : ICommand<Result<Unit>>;

[CircuitBreaker("payments")] // aynı servis, dolayısıyla aynı devre
public sealed record GetPaymentStatus(int OrderId) : IQuery<Result<PaymentStatus>>;
```

| Devre | Ne olur |
|---|---|
| Kapalı | Her şey çalışır. 30 saniye içinde en az 10 istek bitmiş ve yarısı başarısız olmuşsa devre açılır |
| Açık | 30 saniye boyunca her istek `Unavailable` türünde ve `circuit.open` koduyla hemen başarısız olur. ASP.NET Core'da bu 503 demektir. Handler çalışmaz |
| Yarı açık | Deneme için tek istek geçer. Başarılıysa devre kapanır, değilse yeniden açılır |

```csharp
builder.Services.Configure<RequestCircuitBreakerOptions>(o =>
{
    o.BreakDuration = TimeSpan.FromSeconds(15);                  // bütün devreler için
    o.For("payments", payments => payments.FailureRatio = 0.25); // tek devre için
});
```

- **Başarısız sayılanlar:** zaman aşımı, kopan bağlantı, 500 ve üzeri HTTP durumu, sürücünün geçici dediği veritabanı hatası ve `Unavailable` türünde başarısızlık. Geçersiz istek veya bulunamayan kayıt sayılmaz, çünkü servis yanıt vermiştir. Başka kütüphanelerin istisnaları için `ShouldCount` ayarını kullanın.
- **Sıra önemlidir.** `ResilienceBehavior`'dan önce eklenince süresi dolan istek sayılır ve bütün denemeleriyle bir kez sayılır. `CachingBehavior`'dan sonra eklenince devre açıkken de saklanan yanıtlar döner.
- Özniteliği olmayan istek etkilenmez.
- Her sunucu kendi hesabını tutar; yeniden başlatma bütün devreleri kapatır.
- Açılan devre, adı ve son hatanın türüyle birlikte hata olarak loglanır.
- Stream sorguları için değildir.
- İsteğin tümünü değil tek bir `HttpClient`'ı korumak için Microsoft.Extensions.Http.Resilience paketindeki `AddStandardResilienceHandler` metodunu kullanın; onda da devre kesici vardır.

## Öznitelik için kendi behavior'ınız

`[Cached]` gibi bir özniteliği okuyan kendi behavior'ınızı yazarsanız bunu belirtin. Derleme böylece özniteliğin dikkate alındığını bilir:

```csharp
[Honors(typeof(RequirePermissionAttribute))]
public sealed class MyAuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse> { /* ... */ }
```

Sonraki: [EF Core: transaction, outbox, idempotency](efcore.md)
