# Behavior'lar ve başarısız yanıtlar

Behavior, handler'ın çevresinde çalışan koddur: loglama, doğrulama, transaction. Bir kez yazılır, bir kez kaydedilir. En sık gerekenler [hazır gelir](hazir-behaviorlar.md).

```csharp
public sealed class TransactionBehavior<TRequest, TResponse>(ShopDbContext db) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    public async ValueTask<TResponse> Handle(
        TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var response = await next.Invoke(request, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return response;
    }
}
```

- `next.Invoke` pipeline'ın geri kalanını çalıştırır. Çağırmadan dönerseniz handler oluşturulmaz bile.
- `next` birden çok kez çağrılabilir; yeniden deneme yazılabilir.
- Nerede çalışacağına kısıt karar verir. `ICommand<TResponse>` yalnız komutlar demektir.

## Sıra

İlk eklenen en dıştadır:

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))      // hepsini görür, doğrulamanın reddettiklerini de
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(TransactionBehavior<,>)));
```

Generator bunu derlemede okuduğu için parametre bir `typeof` ifadesi olmalıdır.

## Hangi mesajlar

| Kısıt | Çalıştığı yer |
|---|---|
| `where TRequest : IRequest<TResponse>` | bütün istekler |
| `where TRequest : ICommand<TResponse>` | komutlar |
| `where TRequest : IQuery<TResponse>` | sorgular |
| `where TRequest : IRequest<TResponse>, IAuditable` | kendi arayüzünüzü uygulayanlar |
| `class X<TRequest, T> : IPipelineBehavior<TRequest, Result<T>>` | sizin `Result<T>` tipinizi dönenler |

Hiçbir mesaja uymayan behavior uyarı verir ([VMED012](../diagnostics/VMED012.md)).

Bildirimler için `INotificationBehavior<TNotification>`, stream için `IStreamBehavior<TQuery, T>` vardır. Üçü de aynı `AddBehavior` ile eklenir.

## İstisna atmadan başarısız olmak

Geçersiz giriş beklenen bir durumdur. Handler'larınız kendi sonuç tipinizi dönüyorsa ona iki küçük arayüz ekleyin. `IFailureResult` ile behavior hata üretir, `IHasFailure` ile hatayı görür:

```csharp
public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    private Result(T? value, Failure? failure) => (Value, Failure) = (value, failure);

    public T? Value { get; }
    public Failure? Failure { get; }

    public static implicit operator Result<T>(T value) => new(value, null);
    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new(default, failure);
}
```

Artık bir behavior, yanıt tipini bilmeden ve reflection kullanmadan her isteğe yanıt verebilir:

```csharp
return next.Fail(new Failure(FailureKind.Validation, "name.missing", "Ad eksik."));
```

Yanıt tipi `IFailureResult` uygulamıyorsa `Fail`, aynı bilgiyi taşıyan `RequestFailedException` fırlatır. Doğrulama yine çalışır, yalnız daha pahalıdır.

Log, doğrulama, yetki, denetim kaydı, önbellek ve yeniden deneme hazır: [hazır behavior'lar](hazir-behaviorlar.md)
