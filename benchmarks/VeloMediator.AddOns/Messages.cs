using System.ComponentModel;
using FluentValidation;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;

namespace VeloMediator.AddOns;

[MediatorModule]
public sealed partial class AddOnsModule;

/// <summary>Marked as immutable, so that HybridCache returns the same object by hand too, instead of deserializing it for every caller.</summary>
[ImmutableObject(true)]
public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public T? Value { get; init; }

    public Failure? Failure { get; init; }

    public static implicit operator Result<T>(T value) => new() { Value = value };

    public static Result<T> FromFailure(Failure failure) => new() { Failure = failure };
}

public sealed record Plain(string Product) : ICommand<Result<int>>;

[RequirePermission("orders.place")]
public sealed record Guarded(string Product) : ICommand<Result<int>>;

public sealed record PlainQuery(int Page) : IQuery<Result<int>>;

[Cached(CacheScope.Everyone, ExpirationSeconds = 3600)]
public sealed record Stored(int Page) : IQuery<Result<int>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

internal sealed class Handlers : IRequestHandler<Plain, Result<int>>, IRequestHandler<Guarded, Result<int>>, IRequestHandler<PlainQuery, Result<int>>, IRequestHandler<Stored, Result<int>>
{
    public ValueTask<Result<int>> Handle(Plain request, CancellationToken cancellationToken) => new(request.Product.Length);

    public ValueTask<Result<int>> Handle(Guarded request, CancellationToken cancellationToken) => new(request.Product.Length);

    public ValueTask<Result<int>> Handle(PlainQuery request, CancellationToken cancellationToken) => new(request.Page);

    public ValueTask<Result<int>> Handle(Stored request, CancellationToken cancellationToken) => new(request.Page);
}

internal sealed class PlainValidator : AbstractValidator<Plain>
{
    public PlainValidator() => RuleFor(static o => o.Product).NotEmpty().MaximumLength(100);
}

internal sealed class GuardedValidator : AbstractValidator<Guarded>
{
    public GuardedValidator() => RuleFor(static o => o.Product).NotEmpty().MaximumLength(100);
}

internal sealed class Everything : IPermissionChecker
{
    public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken) => new(PermissionResult.Granted);
}

internal sealed class OneUser : IRequestUser
{
    public string? UserId => "u1";

    public string? GroupId => null;
}

internal sealed class NoAudit : IAuditWriter
{
    public ValueTask Write(AuditEntry entry, CancellationToken cancellationToken) => default;
}

/// <summary>Takes every entry of the level Information, as in production, and throws it away.</summary>
internal sealed class NoLog : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => formatter(state, exception);

    public void Dispose()
    {
    }
}
