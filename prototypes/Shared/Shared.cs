using VeloMediator;

namespace Proto.Shared;

public interface IFailureResult<TSelf> where TSelf : IFailureResult<TSelf> { static abstract TSelf Failure(string error); }
public sealed record Result<T>(T? Value, string? Error) : IFailureResult<Result<T>>
{
    public static Result<T> Failure(string error) => new(default, error);
}
public readonly record struct Result(string? Error) : IFailureResult<Result> { public static Result Failure(string error) => new(error); }

// A project-defined shorthand: the generator must see through it.
public interface ICommand : ICommand<Result>;
public interface IAuditable;

public sealed class Trace { public List<string> Steps { get; } = []; }

public sealed class LoggingBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken ct)
    {
        trace.Steps.Add("log");
        return await next.Invoke(request, ct);
    }
}
public sealed class TransactionBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse> where TRequest : ICommand<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken ct) { trace.Steps.Add("tx"); return next.Invoke(request, ct); }
}
/// <summary>A custom message constraint and a self-referencing response constraint.</summary>
public sealed class AuditBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IAuditable where TResponse : IFailureResult<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken ct) { trace.Steps.Add("audit"); return next.Invoke(request, ct); }
}
