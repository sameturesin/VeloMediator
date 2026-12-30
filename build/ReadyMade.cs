// A program that uses all ready-made behaviors as the guide describes them. check-package.sh builds it from the packages.
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.Extensions.Caching.Hybrid;
using VeloMediator;
using VeloMediator.AspNetCore;
using VeloMediator.Behaviors;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMediatorProblemDetails();
builder.Services.AddHybridCache();
builder.Services.AddKeyedSingleton<JsonSerializerOptions>(typeof(IHybridCacheSerializer<>), CacheJson.Default.Options);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IPermissionChecker, ClaimPermissions>();
builder.Services.AddScoped<IRequestUser, Nobody>();
builder.Services.AddSingleton<IAuditWriter, AuditToConsole>();
builder.Services.AddScoped<IValidator<PlaceOrder>, PlaceOrderValidator>();
builder.Services.Configure<RequestLoggingOptions>(o => o.SlowThreshold = TimeSpan.FromMilliseconds(500));
builder.Services.Configure<RequestResilienceOptions>(o => o.QueryRetries = 1);
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(LoggingBehavior<,>))
    .AddBehavior(typeof(AuditBehavior<,>))
    .AddBehavior(typeof(ValidationBehavior<,>))
    .AddBehavior(typeof(AuthorizationBehavior<,>))
    .AddBehavior(typeof(CachingBehavior<,>))
    .AddBehavior(typeof(CircuitBreakerBehavior<,>))
    .AddBehavior(typeof(ResilienceBehavior<,>)));

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/orders", async (ISender sender, CancellationToken ct) => (await sender.Send(new CountOrders(1), ct)).ToHttpResult(r => TypedResults.Ok(r.Value)));
app.MapPost("/orders", async (string product, ISender sender, CancellationToken ct) => (await sender.Send(new PlaceOrder(product), ct)).ToHttpResult(r => TypedResults.Ok(r.Value)));
app.MapDelete("/orders/{id:int}", async (int id, ISender sender, CancellationToken ct) => (await sender.Send(new CancelOrder(id), ct)).ToHttpResult(_ => TypedResults.NoContent()));
app.Run();

[MediatorModule]
public sealed partial class ShopModule;

public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public T? Value { get; init; }

    public Failure? Failure { get; init; }

    public static implicit operator Result<T>(T value) => new() { Value = value };

    public static Result<T> FromFailure(Failure failure) => new() { Failure = failure };
}

[Cached(CacheScope.Everyone, ExpirationSeconds = 300, Tags = ["orders"])]
public sealed record CountOrders(int Page) : IQuery<Result<int>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

[AllowEveryone, InvalidatesCache("orders"), Resilience(TimeoutSeconds = 5), CircuitBreaker("orders")]
public sealed record PlaceOrder(string Product) : ICommand<Result<int>>;

[RequirePermission("orders.cancel")]
public sealed record CancelOrder(int Id) : ICommand<Result<Unit>>;

internal sealed class Orders : IRequestHandler<CountOrders, Result<int>>, IRequestHandler<PlaceOrder, Result<int>>, IRequestHandler<CancelOrder, Result<Unit>>
{
    private static int _count;
    private static int _reads;

    // The first read fails, so that a retry is needed. Later reads show whether the cache was used.
    public ValueTask<Result<int>> Handle(CountOrders request, CancellationToken cancellationToken)
        => Interlocked.Increment(ref _reads) == 1 ? throw new TimeoutException() : new((_reads * 100) + _count);

    public ValueTask<Result<int>> Handle(PlaceOrder request, CancellationToken cancellationToken) => new(Interlocked.Increment(ref _count));

    public ValueTask<Result<Unit>> Handle(CancelOrder request, CancellationToken cancellationToken) => new(Unit.Value);
}

internal sealed class PlaceOrderValidator : AbstractValidator<PlaceOrder>
{
    public PlaceOrderValidator() => RuleFor(o => o.Product).NotEmpty();
}

internal sealed class ClaimPermissions(IHttpContextAccessor accessor) : IPermissionChecker
{
    public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
    {
        var user = accessor.HttpContext?.User;
        return new(user?.Identity?.IsAuthenticated != true ? PermissionResult.NotSignedIn
            : user.HasClaim("permission", permission) ? PermissionResult.Granted
            : PermissionResult.Denied);
    }
}

internal sealed class Nobody : IRequestUser
{
    public string? UserId => null;

    public string? GroupId => null;
}

internal sealed class AuditToConsole : IAuditWriter
{
    public ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
    {
        Console.WriteLine(entry);
        return default;
    }
}

[JsonSerializable(typeof(CachedResponse<Result<int>>))]
internal sealed partial class CacheJson : JsonSerializerContext;
