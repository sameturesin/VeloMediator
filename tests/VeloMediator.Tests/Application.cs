using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

// A small application that all runtime tests share.
[MediatorModule, ModuleHandler(typeof(TurnHandler<Cat, Dog>))]
public sealed partial class TestModule;

public sealed class Trace
{
    public List<string> Steps { get; } = [];

    public override string ToString() => string.Join(" > ", Steps);
}

public interface IAuditable;

public interface IProjectCommand : ICommand<Unit>;

public sealed record GetName(int Id) : IQuery<string>;

public sealed record GetOptionalName(int Id) : IQuery<string?>;

public sealed record CountNames : IQuery<int>;

public sealed record Rename(int Id) : IProjectCommand, IAuditable;

public sealed record Plain : IRequest<string>;

public readonly record struct StructRequest(int Value) : IRequest<int>;


internal sealed class GetNameHandler(Trace trace) : IRequestHandler<GetName, string>, IRequestHandler<GetOptionalName, string?>
{
    public async ValueTask<string> Handle(GetName request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        trace.Steps.Add("handler");
        return $"name {request.Id}";
    }

    // Explicit on purpose: generated code must not assume a public method.
    ValueTask<string?> IRequestHandler<GetOptionalName, string?>.Handle(GetOptionalName request, CancellationToken cancellationToken) => new((string?)null);
}

[HandlerLifetime(Lifetime.Singleton)]
internal sealed class CountNamesHandler : IRequestHandler<CountNames, int>
{
    public ValueTask<int> Handle(CountNames request, CancellationToken cancellationToken) => new(42);
}

internal sealed class RenameHandler(Trace trace) : IRequestHandler<Rename, Unit>
{
    public ValueTask<Unit> Handle(Rename request, CancellationToken cancellationToken)
    {
        trace.Steps.Add("handler");
        return request.Id < 0 ? throw new InvalidOperationException("negative id") : default;
    }
}

[HandlerLifetime(Lifetime.Singleton)]
internal sealed class PlainHandler : IRequestHandler<Plain, string>
{
    public ValueTask<string> Handle(Plain request, CancellationToken cancellationToken) => new("plain");
}

internal sealed class StructRequestHandler : IRequestHandler<StructRequest, int>
{
    public ValueTask<int> Handle(StructRequest request, CancellationToken cancellationToken) => new(request.Value);
}

public sealed record UsesFlaky : IQuery<int>;

public sealed class FlakySwitch
{
    public bool Fail { get; set; } = true;
}

public sealed class FlakyDependency
{
    public FlakyDependency(FlakySwitch @switch)
    {
        if (@switch.Fail)
        {
            throw new InvalidOperationException("constructor failed");
        }
    }

    public int Value { get; } = 7;
}

internal sealed class UsesFlakyHandler(FlakyDependency dependency) : IRequestHandler<UsesFlaky, int>
{
    public ValueTask<int> Handle(UsesFlaky request, CancellationToken cancellationToken) => new(dependency.Value);
}

public sealed class LogBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("log");
        return await next.Invoke(request, cancellationToken);
    }
}

// The parameters are named differently on purpose, and Handle is explicit.
public sealed class CommandBehavior<TMessage, TResult>(Trace trace) : IPipelineBehavior<TMessage, TResult>
    where TMessage : ICommand<TResult>
{
    ValueTask<TResult> IPipelineBehavior<TMessage, TResult>.Handle(TMessage request, RequestPipeline<TMessage, TResult> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("command");
        return next.Invoke(request, cancellationToken);
    }
}

public sealed class QueryBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IQuery<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("query");
        return next.Invoke(request, cancellationToken);
    }
}

public sealed class AuditBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IAuditable, IRequest<TResponse>
    where TResponse : struct, IEquatable<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("audit");
        return next.Invoke(request, cancellationToken);
    }
}

public sealed class RetryBehavior<TRequest, TResponse>(Trace trace) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull, IRequest<TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("first");
        await next.Invoke(request, cancellationToken);
        trace.Steps.Add("second");
        return await next.Invoke(request, cancellationToken);
    }
}

public sealed class ShortCircuitBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => default;
}

public sealed class PassA<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

public sealed class PassB<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

public sealed class PassC<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

public sealed class PassD<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

public sealed class PassE<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

public sealed class PassF<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}

internal static class Application
{
    public static ServiceProvider Build(Action<MediatorBuilder>? behaviors = null, Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection().AddScoped<Trace>().AddSingleton<FlakySwitch>().AddTransient<FlakyDependency>().AddSingleton<Script>().AddScoped<ScopeId>();
        services?.Invoke(collection);
        collection.AddMediator(m =>
        {
            m.AddModule<TestModule>();
            behaviors?.Invoke(m);
        });
        return collection.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static async Task<(TResponse Response, string Trace)> Send<TResponse>(this ServiceProvider provider, IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        await using var scope = provider.CreateAsyncScope();
        var response = await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, cancellationToken);
        return (response, scope.ServiceProvider.GetRequiredService<Trace>().ToString());
    }
}
