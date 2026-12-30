using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors.Tests;

[MediatorModule]
public sealed partial class BehaviorsModule;

public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    private Result(T? value, Failure? failure) => (Value, Failure) = (value, failure);

    public T? Value { get; }

    public Failure? Failure { get; }

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(Failure failure) => new(default, failure);

    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new(default, failure);
}

[RequirePermission("orders.write"), RequirePermission("orders.pay")]
[InvalidatesCache("prices")]
public sealed record Pay(string Name) : ICommand<Result<int>>, ICacheTags
{
    public IEnumerable<string> CacheTags => [$"price:{Name}"];
}

// Its response type cannot hold a failure.
[RequirePermission("orders.write")]
public sealed record Plain(string Name) : ICommand<int>;

[Cached(CacheScope.Everyone, ExpirationSeconds = 60, LocalExpirationSeconds = 30, Tags = ["prices"])]
public sealed record GetPrice(string Name) : IQuery<Result<int>>, ICacheKey, ICacheTags
{
    public string CacheKey => Name;

    public IEnumerable<string> CacheTags => [$"price:{Name}"];
}

[Cached(CacheScope.User)]
public sealed record GetMine(string Name) : IQuery<Result<int>>, ICacheKey
{
    public string CacheKey => Name;
}

[Cached(CacheScope.Group)]
public sealed record GetOurs(string Name) : IQuery<int>, ICacheKey
{
    public string CacheKey => Name;
}

// Unlike a Result<int>, JSON can read its response.
[Cached(CacheScope.Everyone, ExpirationSeconds = 60, LocalExpirationSeconds = 30, Tags = ["prices"])]
public sealed record GetTagged(string Name) : IQuery<int>, ICacheKey
{
    public string CacheKey => Name;
}

public sealed record Uncached(string Name) : IQuery<Result<int>>, ICacheTags
{
    public IEnumerable<string> CacheTags => ["prices"];
}

[Resilience(Retries = 1)]
public sealed record RepeatableCommand(string Name) : ICommand<Result<int>>;

[Resilience(TimeoutSeconds = 0.05, Retries = 0)]
public sealed record QuickQuery(string Name) : IQuery<Result<int>>;

[Resilience(Pipeline = "mine")]
public sealed record NamedPipeline(string Name) : ICommand<Result<int>>;

[CircuitBreaker("bank")]
public sealed record Charge(string Name) : ICommand<Result<int>>;

[CircuitBreaker("bank"), Resilience(TimeoutSeconds = 0.05, Retries = 1)]
public sealed record GetBalance(string Name) : IQuery<Result<int>>;

// Its response type cannot hold a failure.
[CircuitBreaker("mail")]
public sealed record SendMail(string Name) : ICommand<int>;

[RequireFeature("beta"), RequireFeature("search")]
public sealed record Search(string Name) : IQuery<Result<int>>;

[RequirePermission("orders.export"), RequireFeature("export")]
public sealed record Export(int Count) : IStreamQuery<int>;

[Resilience(TimeoutSeconds = 0.3)]
public sealed record Feed : IStreamQuery<int>;

[Resilience(Retries = 2)]
public sealed record RepeatedFeed : IStreamQuery<int>;

public sealed record PlainFeed : IStreamQuery<int>;

/// <summary>What the handlers of a test do. It counts the calls.</summary>
public sealed class Script
{
    private int _calls;

    public int Calls => _calls;

    public Func<int, CancellationToken, ValueTask<Result<int>>> Run { get; set; } = static (call, _) => new(call);

    /// <summary>What a feed returns. A test replaces it.</summary>
    public Func<CancellationToken, IAsyncEnumerable<int>> Feed { get; set; } = static _ => AsyncEnumerable.Range(1, 3);

    public ValueTask<Result<int>> Handle(CancellationToken cancellationToken) => Run(Interlocked.Increment(ref _calls), cancellationToken);
}

internal sealed class Handler(Script script)
    : IRequestHandler<Pay, Result<int>>, IRequestHandler<GetPrice, Result<int>>, IRequestHandler<GetMine, Result<int>>, IRequestHandler<Uncached, Result<int>>, IRequestHandler<Search, Result<int>>,
        IRequestHandler<RepeatableCommand, Result<int>>, IRequestHandler<QuickQuery, Result<int>>, IRequestHandler<NamedPipeline, Result<int>>,
        IRequestHandler<Charge, Result<int>>, IRequestHandler<GetBalance, Result<int>>, IRequestHandler<SendMail, int>,
        IRequestHandler<Plain, int>, IRequestHandler<GetOurs, int>, IRequestHandler<GetTagged, int>, IStreamQueryHandler<Export, int>
{
    public ValueTask<Result<int>> Handle(Pay request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(GetPrice request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(GetMine request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(Uncached request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(Search request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(RepeatableCommand request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(QuickQuery request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(NamedPipeline request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(Charge request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public ValueTask<Result<int>> Handle(GetBalance request, CancellationToken cancellationToken) => script.Handle(cancellationToken);

    public async ValueTask<int> Handle(SendMail request, CancellationToken cancellationToken) => (await script.Handle(cancellationToken)).Value;

    public async ValueTask<int> Handle(Plain request, CancellationToken cancellationToken) => (await script.Handle(cancellationToken)).Value;

    public async ValueTask<int> Handle(GetOurs request, CancellationToken cancellationToken) => (await script.Handle(cancellationToken)).Value;

    public async ValueTask<int> Handle(GetTagged request, CancellationToken cancellationToken) => (await script.Handle(cancellationToken)).Value;

    public async IAsyncEnumerable<int> Handle(Export query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await script.Handle(cancellationToken);
        for (var i = 0; i < query.Count; i++)
        {
            yield return i;
        }
    }
}

internal sealed class FeedHandler(Script script) : IStreamQueryHandler<Feed, int>, IStreamQueryHandler<RepeatedFeed, int>, IStreamQueryHandler<PlainFeed, int>
{
    public IAsyncEnumerable<int> Handle(Feed query, CancellationToken cancellationToken) => script.Feed(cancellationToken);

    public IAsyncEnumerable<int> Handle(RepeatedFeed query, CancellationToken cancellationToken) => script.Feed(cancellationToken);

    public IAsyncEnumerable<int> Handle(PlainFeed query, CancellationToken cancellationToken) => script.Feed(cancellationToken);
}

internal sealed class User : IRequestUser
{
    public string? UserId { get; set; } = "ada";

    public string? GroupId { get; set; } = "math";
}

internal sealed class Permissions : IPermissionChecker
{
    public Dictionary<string, PermissionResult> Granted { get; } = [];

    public List<(string Permission, object Request)> Asked { get; } = [];

    public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
    {
        Asked.Add((permission, request));
        return new(Granted.GetValueOrDefault(permission));
    }
}

internal sealed class Switches : IFeatureSwitches
{
    public HashSet<string> On { get; } = [];

    public List<string> Asked { get; } = [];

    public ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Asked.Add(feature);
        return new(On.Contains(feature));
    }
}

internal sealed class NameValidator<T> : AbstractValidator<T>
{
    public NameValidator(Func<T, string> name, string code, Severity severity = Severity.Error)
        => RuleFor(x => name(x)).NotEmpty().WithName("Name").OverridePropertyName("Name").WithErrorCode(code).WithSeverity(severity);
}

internal sealed class AuditTrail : IAuditWriter
{
    public List<AuditEntry> Entries { get; } = [];

    public bool Fails { get; set; }

    public ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Fails)
        {
            throw new InvalidOperationException("disk full");
        }

        Entries.Add(entry);
        return default;
    }
}

internal sealed class Logs : ILoggerProvider, ILogger
{
    public ConcurrentQueue<(LogLevel Level, string Text, Exception? Exception)> Entries { get; } = [];

    public ILogger CreateLogger(string categoryName) => categoryName.StartsWith("VeloMediator", StringComparison.Ordinal) ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Enqueue((logLevel, formatter(state, exception), exception));

    public void Dispose()
    {
    }
}

/// <summary>An application with one or more of the behaviors.</summary>
internal sealed class App : IAsyncDisposable
{
    public App(Action<MediatorBuilder> behaviors, Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection();
        collection.AddLogging(b => b.Services.AddSingleton<ILoggerProvider>(Logs));
        collection.AddSingleton(Script).AddSingleton<IRequestUser>(User).AddSingleton<IPermissionChecker>(Permissions).AddSingleton<IAuditWriter>(Audit).AddHybridCache();
        services?.Invoke(collection);
        collection.AddMediator(m =>
        {
            m.AddModule<BehaviorsModule>();
            behaviors(m);
        });
        Services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public ServiceProvider Services { get; }

    public Script Script { get; } = new();

    public User User { get; } = new();

    public Permissions Permissions { get; } = new();

    public AuditTrail Audit { get; } = new();

    public Logs Logs { get; } = new();

    public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, cancellationToken);
    }

    public ValueTask DisposeAsync() => Services.DisposeAsync();
}
