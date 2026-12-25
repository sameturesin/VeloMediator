using System.Runtime.CompilerServices;
using VeloMediator;

namespace ModularSample.Kernel;

/// <summary>A message that knows its own rules.</summary>
public interface IValidated
{
    string? Problem { get; }
}

/// <summary>A message that must leave a trace.</summary>
public interface IAudited;

public sealed class ActivityLog
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public void Add(string line) => _lines.Add(line);
}

/// <summary>Runs for every request.</summary>
public sealed class LogBehavior<TRequest, TResponse>(ActivityLog log) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        log.Add($"{typeof(TRequest).Name} started");
        var response = await next.Invoke(request, cancellationToken);
        log.Add($"{typeof(TRequest).Name} finished");
        return response;
    }
}

/// <summary>Answers without calling the handler. Fail builds the response, whatever its type is.</summary>
public sealed class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IValidated
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => request.Problem is { } problem
            ? new(next.Fail(new(FailureKind.Validation, "invalid", problem)))
            : next.Invoke(request, cancellationToken);
}

/// <summary>Has a constraint of its own, so modules with internal requests declare it with [ModuleBehavior].</summary>
public sealed class AuditBehavior<TRequest, TValue>(ActivityLog log) : IPipelineBehavior<TRequest, Result<TValue>>
    where TRequest : IRequest<Result<TValue>>, IAudited
{
    public async ValueTask<Result<TValue>> Handle(TRequest request, RequestPipeline<TRequest, Result<TValue>> next, CancellationToken cancellationToken)
    {
        var result = await next.Invoke(request, cancellationToken);
        log.Add($"audit: {typeof(TRequest).Name} {(result.Failure is null ? "succeeded" : "failed")}");
        return result;
    }
}

/// <summary>Runs around each handler of a notification.</summary>
public sealed class LogNotificationBehavior<TNotification>(ActivityLog log) : INotificationBehavior<TNotification>
    where TNotification : INotification
{
    public ValueTask Handle(TNotification notification, NotificationPipeline<TNotification> next, CancellationToken cancellationToken)
    {
        log.Add($"{typeof(TNotification).Name} delivered");
        return next.Invoke(notification, cancellationToken);
    }
}

/// <summary>Counts the items of a stream while they pass.</summary>
public sealed class CountItemsBehavior<TQuery, T>(ActivityLog log) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    public async IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var item in next.Invoke(query, cancellationToken))
        {
            count++;
            yield return item;
        }

        log.Add($"{typeof(TQuery).Name} returned {count} items");
    }
}
