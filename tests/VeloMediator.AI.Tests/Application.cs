using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Behaviors;

namespace VeloMediator.AI.Tests;

[MediatorModule]
public sealed partial class AIModule;

public sealed record Order(int Id, string Product, string User);

public enum Sort
{
    Newest,
    Oldest,
}

public sealed record Period(DateOnly From, DateOnly? To = null);

[AITool("Finds one order by its number.", Name = "find_order")]
[RequirePermission("orders.read")]
public sealed record FindOrder([property: Description("The number of the order.")] int OrderId) : IQuery<Outcome<Order>>, ICacheKey
{
    public string CacheKey => $"{OrderId}";
}

[AITool("Counts orders.")]
[AllowEveryone]
public sealed record CountOrders(Period Period, Sort Sort = Sort.Newest, string? Product = null) : IQuery<int>;

[AITool("Always fails.")]
[AllowEveryone]
public sealed record Broken(bool Expected) : IQuery<int>;

[AITool("Checks its input.")]
[AllowEveryone]
public sealed record Picky : IQuery<int>
{
    public Picky(int size) => Size = size > 0 ? size : throw new ArgumentOutOfRangeException(nameof(size), "secret rule");

    public int Size { get; }
}

public sealed record NotOffered : IQuery<int>;

/// <summary>A result type as an application would write it.</summary>
public sealed record Outcome<T>(T? Value, Failure? Failure) : IFailureResult<Outcome<T>>, IHasFailure
{
    static Outcome<T> IFailureResult<Outcome<T>>.FromFailure(Failure failure) => new(default, failure);
}

/// <summary>The user of a scope.</summary>
public sealed class CurrentUser : IPermissionChecker
{
    public string? Name { get; set; }

    public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
        => new(Name is null ? PermissionResult.NotSignedIn : Name == "guest" ? PermissionResult.Denied : PermissionResult.Granted);
}

internal sealed class Handlers(CurrentUser user) : IRequestHandler<FindOrder, Outcome<Order>>, IRequestHandler<CountOrders, int>, IRequestHandler<Broken, int>, IRequestHandler<Picky, int>, IRequestHandler<NotOffered, int>
{
    public static CountOrders? LastCount { get; private set; }

    public ValueTask<Outcome<Order>> Handle(FindOrder request, CancellationToken cancellationToken) => new(request.OrderId switch
    {
        404 => new Outcome<Order>(null, new Failure(FailureKind.NotFound, "orders.not-found", "There is no such order.", [new("OrderId", "unknown", "Not known.")])),
        _ => new Outcome<Order>(new(request.OrderId, "keyboard", user.Name!), null),
    });

    public ValueTask<int> Handle(CountOrders request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastCount = request;
        return new(3);
    }

    public ValueTask<int> Handle(Broken request, CancellationToken cancellationToken)
        => throw (request.Expected ? new RequestFailedException(new Failure(FailureKind.Unavailable, "down", "Try later.")) : new InvalidOperationException("secret"));

    public ValueTask<int> Handle(Picky request, CancellationToken cancellationToken) => new(request.Size);

    public ValueTask<int> Handle(NotOffered request, CancellationToken cancellationToken) => new(0);
}

internal static class App
{
    public static ServiceProvider Create(Action<AIToolOptions>? configure = null) => new ServiceCollection()
        .AddMediator(static m => m.AddModule<AIModule>().AddBehavior(typeof(AuthorizationBehavior<,>)))
        .AddMediatorTools(configure ?? (static o => o.SelectResponse = static r => r is Outcome<Order> outcome ? outcome.Value : r))
        .AddScoped<CurrentUser>().AddScoped<IPermissionChecker>(static p => p.GetRequiredService<CurrentUser>())
        .BuildServiceProvider(validateScopes: true);

    public static AsyncServiceScope ScopeOf(this ServiceProvider provider, string? user)
    {
        var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().Name = user;
        return scope;
    }
}
