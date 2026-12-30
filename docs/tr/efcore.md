# EF Core: transaction, outbox, idempotency

```shell
dotnet add package VeloMediator.EntityFrameworkCore
```

```csharp
builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure()));
builder.Services.AddMediatorDatabase<ShopDb>();
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    // log, doğrulama, yetki, önbellek, dayanıklılık
    .AddBehavior(typeof(TransactionBehavior<,>))
    .AddBehavior(typeof(IdempotencyBehavior<,>)));
```

Outbox ve idempotency için context'te üç tablo ve bir sequence gerekir. Şu satırı ve bir migration ekleyin:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables(); // veya AddMediatorTables("messaging")
```

| Bölüm | Çalıştığı veritabanları |
|---|---|
| Transaction ve domain event | EF Core'un bütün ilişkisel sağlayıcıları |
| Outbox, inbox, idempotency | SQL Server ve PostgreSQL. SQL Server 2022 ve PostgreSQL 17 üzerinde test edildi |

[Denemek için bir program](../../samples/OutboxSample)

## Transaction

Her komut tek bir transaction içinde çalışır. Sorgular çalışmaz.

- **Başarı:** behavior `SaveChangesAsync` çağırır ve commit eder. Handler'ın kaydetmesi gerekmez. İsterse kaydedebilir, örneğin veritabanının verdiği numarayı almak için.
- **Exception veya `Failure` taşıyan yanıt:** her şey geri alınır, handler'ın önceden kaydettikleri de. Context değişikliklerini unutur; böylece aynı scope'taki sonraki komut onları yanlışlıkla kaydetmez.
- **Bir handler'ın gönderdiği komut** aynı transaction'a katılır. İçteki komut başarısız olur da dıştaki yine de başarı bildirirse exception oluşur ve hiçbir şey kaydedilmez.
- **Sizin başlattığınız transaction**'a katılınır ve o açık bırakılır.
- **İptal**, commit başlayana kadar her şeyi geri alır. Commit'in kendisi iptal edilmez, çünkü gerçekleşip gerçekleşmediğini kimse söyleyemezdi.

### Yeniden deneme

`EnableRetryOnFailure` açıksa, deadlock gibi geçici bir hatadan sonra **handler'ın tamamı** yeni bir transaction ve boş bir change tracker ile tekrar çalışır. Bu yüzden e-posta sunucusu gibi başka sistemlere yapılan çağrıları handler'a koymayın. Outbox bunun içindir.

Bağlantı commit sırasında koparsa değişiklik kaydedilmiş de olabilir, edilmemiş de. Bu durumda komut tekrarlanmaz ve `CommitOutcomeUnknownException` alırsınız. Aynı idempotency anahtarını tekrar gönderen istemci iki durumda da doğru yanıtı alır.

## Domain event

Entity, başından geçenleri toplar. Handler'ların ne zaman çalışacağını event'in tipi söyler:

| Tip | Handler'lar ne zaman çalışır | Bir handler hata verirse |
|---|---|---|
| `IDomainEvent` | transaction'ın **içinde**, değişiklikler kaydedilmeden hemen önce | bütün komut geri alınır |
| `IOutboxMessage` | commit'ten **sonra**, arka planda | başarana veya vazgeçilene kadar tekrarlanır |

```csharp
public sealed class Order : IHasDomainEvents
{
    private readonly List<INotification> _events = [];

    public void Cancel()
    {
        IsCancelled = true;
        _events.Add(new StockReleased(Product, Count));       // IDomainEvent
        _events.Add(new CancellationMailDue(Id, Customer));   // IOutboxMessage
    }

    public IReadOnlyCollection<INotification> DomainEvents => _events;

    public void ClearDomainEvents() => _events.Clear();
}
```

- Domain event handler'ları aynı `DbContext`'i kullanır ve yeni event oluşturan entity'leri değiştirebilir. Kaydetmeleri gerekmez.
- Event'ler context kaydederken okunur. `ExecuteUpdate` entity'lere uğramaz, bu yüzden event oluşturmaz.
- Yeni entity'nin anahtarını veritabanı veriyorsa event, anahtar oluşmadan önce yaratılır. Kendiniz ürettiğiniz bir `Guid` kullanın veya önce kaydedip event'i sonra oluşturun.
- `AddMediatorTables`, EF Core'a `DomainEvents`'in bir ilişki olmadığını söyler. Tabloları kullanmıyorsanız `modelBuilder.Ignore<INotification>()` yazın.

## Outbox

E-postayı commit'ten sonra gönderirseniz, süreç arada durduğunda e-posta kaybolur. Commit'ten önce gönderirseniz hiç gerçekleşmemiş bir şeyi duyurabilirsiniz. Outbox, mesajı veriyle **aynı commit'te** saklar ve arka plandaki bir worker onu teslim eder.

```csharp
[MessageName("orders.cancellation-mail-due.v1")]
public sealed record CancellationMailDue(int OrderId, string Customer) : IOutboxMessage;

internal sealed class SendCancellationMail(IMailer mailer) : INotificationHandler<CancellationMailDue> { /* her zamanki gibi */ }
```

Mesajı entity içinde oluşturun veya kaydetmeden önce `db.AddToOutbox(new CancellationMailDue(...))` ile doğrudan ekleyin. İkisi komutların dışında da çalışır. `Publish` kullanmayın, outbox'ı atlar ([VMED034](../diagnostics/VMED034.md)).

### En az bir kez

**Mesaj en az bir kez teslim edilir, yani bir handler onu yeniden görebilir.** Paket, önleyebildiğini önler:

- Her handler kendi transaction'ında çalışır. Aynı transaction'da *inbox*, bu handler'ın bu mesajı bitirdiğini not eder. Bu yüzden handler'ın **veritabanında** yaptığı değişiklikler, süreç işin ortasında çökse bile bir kez olur.
- Birkaç handler'dan biri hata verirse yalnız o tekrarlanır.

Önleyemediği durum: e-posta sunucusu mesajı kabul etti, ama not kaydedilmeden süreç çöktü. İkinci e-posta sorun olacaksa karşı sistemin tanıdığı bir kimlik gönderin.

Siz istemedikçe mesajlar arasında garanti edilen bir sıra yoktur.

### Sırayla

Bazı mesajlar birbirinin önüne geçmemelidir: iki kez "adres değişti" veya "stok 5" ve "stok 3". Bunlara bir anahtar verin (1.0.0-preview.4 ve sonrası):

```csharp
[MessageName("stock.changed.v1")]
public sealed record StockChanged(int ProductId, int Count) : IOrderedMessage
{
    string IOrderedMessage.OrderingKey => $"product:{ProductId}"; // açık (explicit) uygulama, saklanan JSON'a girmesin diye
}
```

- Anahtarı aynı olan mesajlar, kaydedildikleri sırayla birer birer teslim edilir; bütün sunucularda ve bütün mesaj tiplerinde. Sıradaki, öncekinin **bütün handler'ları** bitince başlar. Diğer anahtarlar beklemez.
- **Hata veren mesaj, anahtarını durdurur**: denemeler arasındaki beklemede ve ondan vazgeçildikten sonra da. Sonrakileri teslim etmek sırayı kalıcı olarak bozardı. Nedeni giderip `RetryOutboxMessageAsync` çağırın veya mesajı `CancelOutboxMessageAsync` ile silin. Bu yüzden `GivenUp` sayısını izleyin.
- Aynı anda çalışan iki komutun sırası yoktur. Önemliyse ikisi de concurrency token'lı aynı satırı değiştirsin.
- Dar bir anahtar seçin, örneğin bir sipariş veya bir ürün. Bir anahtarın altındaki her şey tek tek işlenir.
- İleri bir zamana bırakılan mesajın anahtarı olamaz, çünkü diğerlerinin hepsi onu beklerdi.

### Kim neden oldu?

Tablo, mesaj saklandığı andaki [`IRequestUser`](hazir-behaviorlar.md) değerlerini de tutar: `UserId` ve `GroupId` (1.0.0-preview.4 ve sonrası). Handler'lar bunları geri alır: handler veya onun `DbContext`'i oluşturulmadan önce worker, `IRequestUser` servisiniz `IRestorableRequestUser` uyguluyorsa `Restore` metodunu çağırır.

```csharp
internal sealed class CurrentUser(IHttpContextAccessor http) : IRestorableRequestUser
{
    private (string? User, string? Group)? _restored;

    public string? UserId => _restored is { } r ? r.User : http.HttpContext?.User.FindFirst("sub")?.Value;

    public string? GroupId => _restored is { } r ? r.Group : http.HttpContext?.User.FindFirst("tenant")?.Value;

    public void Restore(string? userId, string? groupId) => _restored = (userId, groupId);
}
```

- [`AddHttpRequestUser`](aspnetcore.md#isteği-kim-gönderiyor) ile gelen servis bunu zaten yapar. Böylece denetim kaydı ve kiracı filtresi handler'larda ve onların sakladığı mesajlarda da doğru çalışır.
- **Yalnız kimlikler saklanır, izinler saklanmaz.** İzinler teslime kadar değişebilir; bu yüzden `HttpContext` kullanan bir `IPermissionChecker` handler içinde "oturum açılmamış" der. İzni, mesajı saklayan komutta denetleyin.
- `AddDbContextPool` ile gelen context hiçbir scope'a ait değildir; komut dışında eklenen mesajlarının kullanıcısı olmaz.
- Kimlikler, mesaj durduğu sürece tabloda kalır.

### Birden çok sunucu, hata, çökme

- Worker istediğiniz kadar sunucuda çalışabilir. Satırlar `FOR UPDATE SKIP LOCKED` veya `UPDLOCK, READPAST, ROWLOCK` ile kilitlenir; sunucular birbirini beklemeden işi paylaşır.
- Worker mesajı sınırlı bir süre için *kiralar*, varsayılan 5 dakikadır. Sunucu ölürse süre dolunca başka biri devralır. Handler'lar kiralama bitmeden kısa süre önce iptal edilir; bu yüzden cancellation token'a uymalı ve bu süreden kısa sürmelidir.
- Hatadan sonra bekleme 5 saniyeden başlar, en çok 1 saate çıkar. 10 denemeden sonra mesajdan vazgeçilir: `GivenUpAt` dolu olarak tabloda kalır, bir hata loglanır. Nedeni giderdikten sonra `db.RetryOutboxMessageAsync(id)` onu yeniden teslim eder.
- **Yeni mesajlar önce gider.** Uygulama teslim edebileceğinden çok mesaj aldığı sürece, yeni denemeyi veya zamanını bekleyen mesajlar planlanandan geç gider. [Durumu](#izleme) izleyin; `Parallelism` değerini artırın veya sunucu ekleyin.
- Kapanışta, host beklediği sürece çalışan handler'lar işini bitirebilir. Sonra iptal edilirler ve mesajları hemen sıradaki sunucuya geçer.
- Trace, komuttan handler'a ve handler'ın ürettiği yeni mesajlara kadar sürer.

```csharp
builder.Services.AddMediatorDatabase<ShopDb>(o =>
{
    o.Parallelism = 8;                          // bu süreçte aynı anda işlenen mesaj; varsayılan 4
    o.PollingInterval = TimeSpan.FromSeconds(5); // yalnız başka sunucuların mesajları ve yeniden denemeler için; varsayılan 2 sn
    o.Lease = TimeSpan.FromMinutes(10);
    o.MaxAttempts = 20;
    o.KeepDelivered = TimeSpan.FromDays(1);     // varsayılan 7 gün
    o.RunWorker = false;                        // yalnız yazan programlarda
});
```

Aynı süreçten gelen mesaj commit'ten hemen sonra teslim edilir, worker sıradaki kontrolü beklemez. Bu sinyal yalnız behavior commit ettiğinde veya `SaveChanges` transaction olmadan çalıştığında gönderilir. Kendi commit'inizden sonra mesajı sıradaki kontrol bulur.

### Şimdi değil, sonra

Bir mesaj zamanını bekleyebilir (1.0.0-preview.4 ve sonrası): yarınki hatırlatma veya 15 dakika sonra biten rezervasyon.

```csharp
var reminder = db.AddToOutbox(new PaymentReminderDue(order.Id), clock.GetUtcNow().AddDays(1)); // mesajın kimliğini döner
await db.CancelOutboxMessageAsync(reminder, cancellationToken);                                // zamanında ödendiyse
```

- Verinizle aynı commit'te saklanır, yeniden başlatmada kaybolmaz, zamanı gelince ilk kontrolde teslim edilir.
- Event oluşturan entity zaman seçemez. Bir `IDomainEvent` oluşturun ve handler'ında `AddToOutbox` çağırın; ikisi aynı transaction'dadır.
- `CancelOutboxMessageAsync` sizin transaction'ınıza dahildir. Teslim başladıysa false döner; bu yüzden handler, hatırlatmanın hâlâ gerekli olup olmadığına baksın.
- Zaman verilmeyen `AddToOutbox` da mesajın kimliğini döner (1.0.0 ve sonrası); örneğin mesajı tabloda aramak için.
- Her gece tekrarlanan iş için [yinelenen komut](#yinelenen-komutlar) kullanın. Bu özellik, tek bir zamanda tek bir mesaj içindir.

### İzleme

Vazgeçilen mesaj bir insanı bekler, yani birinin haberi olmalıdır (1.0.0-preview.4 ve sonrası):

```csharp
var status = await db.GetOutboxStatusAsync(cancellationToken);
```

| Özellik | Anlamı |
|---|---|
| `Waiting`, `OldestWaiting` | Şimdi teslim edilebilir. En eskisi dakikalardır bekliyorsa worker'lar yetişemiyor veya çalışmıyordur |
| `Running` | Handler'ları çalışıyor |
| `Retrying` | Hata verdi, sıradaki denemeyi bekliyor |
| `Scheduled` | İleri bir zaman için |
| `GivenUp` | Çok kez hata verdi. `db.RetryAllOutboxMessagesAsync()` hepsini, `RetryAllOutboxMessagesAsync("orders.receipt-due.v1")` bu addakileri yeniden teslim eder; `CancelOutboxMessageAsync(id)` birini siler |

ASP.NET Core health check örneği:

```csharp
internal sealed class OutboxCheck(ShopDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = await db.GetOutboxStatusAsync(cancellationToken);
        return status.GivenUp == 0 && status.OldestWaiting < TimeSpan.FromMinutes(5)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"{status.GivenUp} mesajdan vazgeçildi, en eskisi {status.OldestWaiting} süredir bekliyor.");
    }
}

builder.Services.AddHealthChecks().AddCheck<OutboxCheck>("outbox");
```

Worker aynı sayıları 15 saniyede bir ve yalnız dinleyen varken [metrik](izleme.md) olarak da bildirir: `velomediator.outbox.state` etiketli `velomediator.outbox.messages` ve saniye olarak `velomediator.outbox.oldest_waiting`. `velomediator.outbox.context` etiketi context'in adıdır. **Her sunucu bütün veritabanının sayılarını bildirir**; sunucular arasında toplamı değil en büyüğü alın.

### Worker olmadan ve testlerde

`DeliverOutboxAsync`, zamanı gelmiş her şeyi hemen teslim eder ve hiçbir şey kalmayınca döner (1.0.0-preview.4 ve sonrası). Bkz. [test](test.md#outbox). `RunWorker = false` ile arada bir başlatılan programlara da uygundur.

### Ad ve sürüm

Tabloda sınıfın adı değil, `[MessageName]` içindeki ad durur. Sınıfın adını ve yerini değiştirebilirsiniz. Tablodan yalnız bu uygulamada handler'ı olan tipler oluşturulabilir; değiştirilmiş bir satır başka bir tip yükletemez.

Eski mesajlar onlarsız da anlamlıysa yeni özellik ekleyebilirsiniz. Başka her değişiklikte sonraki sürümle (`...v2`) yeni bir sınıf ekleyin ve eski mesajlar bitene kadar eskisini tutun. Kademeli güncelleme sırasında eski bir sunucu yeni bir adla karşılaşabilir. Daha sonra yeniden dener, böylece mesajı yeni bir sunucu alır.

**Bunu derleme sizin için izleyebilir** (1.0.0-preview.4 ve sonrası). Şu komutu bir kez çalıştırın ve outbox mesajı olan her projenin yanına yazdığı `stored-messages.txt` dosyasını depoya ekleyin:

```shell
dotnet build -p:VeloMediatorUpdateStoredMessages=true
```

Bundan sonra, saklanan mesajların uyamayacağı bir değişiklik uyarı verir ([VMED038](../diagnostics/VMED038.md)): örneğin varsayılanı olmayan yeni bir özellik veya adı değişen bir özellik. Zararsız bir değişiklikten sonra derleme, komutu yeniden çalıştırmanızı ister ([VMED039](../diagnostics/VMED039.md)). Komut, bozan bir değişikliği asla kaydetmez. Kendi `JsonConverter`'ınızın ne yazdığı denetlenmez.

Mesajlar temizlenene kadar okunabilir JSON olarak saklanır. Kişisel veri yerine kimlik numarası saklayın. Loglarda yalnız ad, kimlik ve exception bulunur. **Exception, handler'ınızın fırlattığı biçimde loglanır**; metnine içerik koymayın.

## Yinelenen komutlar

Kaç sunucu olursa olsun zamanı gelince çalışan komut (1.0.0-preview.4 ve sonrası):

```csharp
builder.Services.AddRecurringCommand("shop.delete-old-baskets", "0 2 * * *", at => new DeleteOldBaskets(at.AddDays(-30)), o =>
{
    o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"); // varsayılan UTC
    o.UserId = "system";                                                 // IRequestUser için; varsayılan: kimse
});

protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables().AddRecurringCommandTable(); // sonra bir migration
```

Bütün behavior'lardan geçen sıradan bir komuttur. `at`, çalışmanın planlandığı zamandır; geç kalan çalışma da doğru günü işler.

| Zamanlama | Çalışır |
|---|---|
| `0 2 * * *` | her gece saat ikide |
| `*/15 8-17 * * MON-FRI` | mesai saatlerinde 15 dakikada bir |
| `30 6 1 * *` | ayın birinde altı buçukta |
| `@hourly`, `@daily`, `@weekly`, `@monthly`, `@yearly` | her birinin başında |

Alanlar sırayla dakika, saat, ayın günü, ay ve haftanın günüdür. İki gün alanı da doluysa cron'daki gibi birinin tutması yeter. Geçersiz zamanlama, uygulama başlarken istisna fırlatır.

- **Tek sunucu çalıştırır.** Çalışmanın bittiği, komutun transaction'ında not edilir. Böylece veritabanındaki değişiklikler, süreç ortada çökse bile her çalışmada bir kez olur: yaklaşık bir dakika sonra başka bir sunucu çalışmayı tekrarlar. `TransactionBehavior` yoksa veya başka sistemlere çağrı varsa, çökmeden sonra bir çalışma iki kez olabilir.
- **Kendisiyle çakışmaz.** Çalışma uzun sürdüğü veya hiçbir sunucu açık olmadığı için kaçırılan zamanlar bir kez sayılır. `SkipAfter` ile fazla geciken çalışma atlanır.
- **Başarısız çalışma** tekrarlanır: 1 ve 2 dakika arayla 3 deneme. Sonra bir hata loglanır ve zamanlama devam eder. Bir deneme en çok 1 saat sürebilir (`TimeLimit`).
- Zamanından en çok 10 saniye sonra başlar.
- `db.RunRecurringCommandNowAsync("shop.delete-old-baskets")` onu hemen çalıştırır, örneğin bir yönetim sayfasından. `RecurringCommands` tablosu sıradaki zamanı, son başarıyı ve son hatayı gösterir.
- **Saat değişince:** o saatin olmadığı gecede 02:30 çalışması 03:30'da olur. Saatin iki kez yaşandığı gecede bir kez çalışır.
- Zamanlamayı değiştirirseniz yenisi, ilk yeni sunucu başlayınca geçerli olur. Kademeli güncelleme sırasında yeniden başlayan eski bir sunucu kendi zamanlamasını geri koyabilir; yeni sunucular bunu 10 dakika sonra düzeltir.
- Komutta `[RequirePermission]` varsa izin denetleyiciniz `UserId` ile verdiğiniz kullanıcıyı kabul etmelidir.

## Idempotency

Kullanıcı düğmeye iki kez basar veya yanıt kaybolduğu için istemci isteği tekrarlar. İstemciden gelen bir anahtarla komut bir kez çalışır, her tekrar saklanan yanıtı alır:

```csharp
public sealed record PlaceOrder(string IdempotencyKey, string Product) : ICommand<Result<int>>, IIdempotent;

app.MapPost("/orders", (OrderBody body, [FromHeader(Name = "Idempotency-Key")] string key, ISender sender, CancellationToken ct)
    => sender.Send(new PlaceOrder(key, body.Product), ct));
```

| Durum | Yanıt |
|---|---|
| Kullanıcı, komut, anahtar ve içerik aynı | Saklanan yanıt. Handler çalışmaz |
| Anahtar aynı, içerik farklı | `Conflict` türünde `Failure`, kodu `idempotency.key-reused` |
| İkisi aynı anda | İkincisi birinciyi bekler, sonra onun yanıtını alır |
| Birincisi başarısız oldu | Hiçbir şey saklanmadı. Komut aynı anahtarla yeniden gönderilebilir |
| Anahtar yok veya 200 karakterden uzun | `Validation` türünde `Failure`, kodu `idempotency.key-invalid` |

- Anahtar, komutun transaction'ında saklanır. Yalnız birinin var olduğu bir an yoktur.
- Anahtarlar kullanıcıya aittir; bu yüzden bir [`IRequestUser`](hazir-behaviorlar.md) kaydedin. **Oturum açmamış bütün kullanıcılar aynı anahtar alanını paylaşır**; orada tahmin edilmesi zor anahtarlar kullanın, örneğin rastgele bir `Guid`.
- Yanıt 1 gün boyunca JSON olarak saklanır (`KeepResponses`). Sonra aynı anahtar komutu yeniden çalıştırır. JSON'dan geri okunamayan bir tip, ilk tekrarda değil ilk çağrıda exception verir. Kendi `Result` tipiniz büyük olasılıkla JSON'un kullanabileceği bir constructor veya `JsonConverter` ister; ayarlar `o.Json` ile verilir.
- Yanıt tipi `Failure` desteklemiyorsa yukarıdaki başarısızlıklar exception olur.

## Birden çok context

Hangi projenin hangi context'i kullandığını söyleyin:

```csharp
builder.Services.AddMediatorDatabase<OrdersDb>(o => o.ForProjectOf<OrdersModule>());
builder.Services.AddMediatorDatabase<BillingDb>(o => o.ForProjectOf<BillingModule>());
```

Komut, kendi projesinin context'ini kullanır. Outbox handler'ı, handler'ın bulunduğu projenin context'ini kullanır ve inbox kaydı orada saklanır. Böylece mesaj bir veritabanından diğerine geçebilir ve handler'ın işi yine bir kez olur. İki veritabanını kapsayan tek transaction mümkün değildir.

## 1.0.0-preview.3'ten geçiş

Outbox tablosuna `UserId`, `GroupId`, `OrderingKey` ve `Position` sütunları, bir index ve `OutboxPositions` sequence'i eklenir. Bir migration ekleyin ve yeni sürüm başlamadan **önce** uygulayın. Yinelenen komutların ve denetim kaydının tabloları yenidir ve yalnız kullanırsanız gerekir. Yeni sütunların hepsi boş kalabilir, bu yüzden kademeli güncellemede eski sürümlü sunucular çalışmaya devam eder. `IOrderedMessage`'ı eski sunucu kalmadığında kullanın, çünkü eski worker sırayı bilmez.

## Sınırlar

- EF Core'un kendisi native AOT'yi tam desteklemez, bu yüzden bu paket de desteklediğini söylemez.
- Bu, farklı uygulamalar arasında bir mesaj kuyruğu değildir. Kuyruğa ulaşmak için bir outbox handler'ı içinden ona yayımlayın.

Sonraki: [ASP.NET Core'da hatalar](aspnetcore.md)
