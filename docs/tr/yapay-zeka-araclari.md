# Yapay zekâ modelleri için araçlar

1.0.0-preview.4 ve sonrası. Uygulamanızdaki bir model "siparişim nerede?" sorusunu ancak uygulamanıza sorabilirse yanıtlar. Seçtiğiniz sorguları ona araç olarak sunun:

```shell
dotnet add package VeloMediator.AI --prerelease
```

```csharp
[AITool("Finds one order of the user by its number.")]
[RequirePermission("orders.read")]
public sealed record GetOrder([property: Description("The number of the order, for example 1042.")] int Id) : IQuery<Result<Order>>;

builder.Services.AddMediatorTools();
```

Araçları [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) sohbet istemcisine verin. Arkada hangi modelin olduğu fark etmez:

```csharp
app.MapPost("/chat", async (string question, IChatClient client, IServiceProvider services, CancellationToken ct) =>
{
    var options = new ChatOptions { Tools = [.. services.GetMediatorTools()] };
    return (await client.GetResponseAsync(question, options, ct)).Text;
});

builder.Services.AddChatClient(yourClient).UseFunctionInvocation(); // modelin istediği araçları çalıştırır
```

`[AITool]` içindeki metin model içindir: sorgunun neyi yanıtladığını ve ne zaman kullanılacağını yazın. `System.ComponentModel` içindeki `[Description]` bir özelliği açıklar. Aracın adı sınıfın adıdır; `Name` ile değiştirebilirsiniz.

## Model ne yapabilir, ne yapamaz

Model, kandırılabilen bir çağırandır. Okuduğu bir e-posta veya web sayfası ona talimat verebilir. Bu yüzden:

- **Yalnız sorgular.** `[AITool]` taşıyan komut derlenmez ([VMED041](../diagnostics/VMED041.md)).
- **Yalnız sizin işaretledikleriniz**, o da `[RequirePermission]` veya `[AllowEveryone]` ile ([VMED042](../diagnostics/VMED042.md)).
- **Yalnız kullanıcının yapabildikleri.** Her çağrı isteğin scope'unda bütün behavior'lardan geçer; `AuthorizationBehavior` sohbet eden kullanıcının iznini denetler. Log, önbellek ve süre sınırı her zamanki gibi çalışır.

Size kalanlar:

- **Kullanıcıyı mesajdan almayın.** Bütün özellikleri model doldurur. `GetOrders(int UserId)` ona başkasını sorma imkânı verir. Kullanıcıyı `IRequestUser`'dan alın veya izin denetleyicisinde karşılaştırın.
- **Yanıt, modelin sağlayıcısına gider.** Entity'yi değil, bu iş için küçük bir tip döndürün.
- **Uzun listeleri sınırlayın.** Bin satır modelin belleğini doldurur ve para tutar. Üst sınırı olan bir sayfa boyutu kullanın.

## Modele ne gider

Yanıt JSON olarak gider. Sonuç tipi kullanıyorsanız değeri bütün araçlar için bir kez çıkarın:

```csharp
builder.Services.AddMediatorTools(o => o.SelectResponse = response => response is IResult r ? r.Value : response); // IResult: sizin arayüzünüz
```

Başarısızlık da bir yanıttır; model onu açıklayabilir veya başka bir şey deneyebilir:

```json
{"error":{"code":"orders.not-found","message":"There is no such order."}}
```

Yanlış argümanlarda da aynısı `invalid_arguments` koduyla olur. Argümanlar katı okunur: bilinmeyen veya eksik argüman reddedilir. **`Failure` içindeki mesaj modele ulaşır**, HTTP istemcisine ulaştığı gibi. İstisna ulaşmaz: sohbet istemcisi genel bir metinle yanıt verir ve istisnayı loglar.

## Model Context Protocol sunucusunda

Araçlar, protokolün [C# SDK'sında](https://github.com/modelcontextprotocol/csharp-sdk) da çalışır. Sunucu her çağrı için bir scope açar; bu yüzden araçları kök sağlayıcıdan alın:

```csharp
builder.Services.AddOptions<McpServerOptions>().Configure<IServiceProvider>((options, services) =>
    options.ToolCollection = [.. services.GetMediatorTools().Select(tool => McpServerTool.Create(tool))]);
```

Orada kimin oturum açtığını sunucunun kimlik doğrulaması belirler. Kimlik doğrulama yoksa yalnız `[AllowEveryone]` taşıyan araçlar yanıt verir.

Native AOT ve test için [İngilizce sayfaya](../guide/ai-tools.md) bakın.

Sonraki: [sık yapılan hatalar](sik-hatalar.md)
