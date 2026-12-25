using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
[assembly: MediatorOptions(Namespace = "Bench.MediatorSingleton.Generated", ServiceLifetime = ServiceLifetime.Singleton)]

namespace Bench.MediatorSingleton;

public sealed class Pong { public static readonly Pong Value = new(); }
public sealed record Ping : IRequest<Pong>;
public sealed record PingAsync : IRequest<Pong>;
public sealed class PingHandler : IRequestHandler<Ping, Pong> { public ValueTask<Pong> Handle(Ping r, CancellationToken ct) => new(Pong.Value); }
public sealed class PingAsyncHandler : IRequestHandler<PingAsync, Pong> { public async ValueTask<Pong> Handle(PingAsync r, CancellationToken ct) { await Task.Yield(); return Pong.Value; } }
public abstract class Pass<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse> where TMessage : IMessage
{ public ValueTask<TResponse> Handle(TMessage m, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken ct) => next(m, ct); }
public sealed class B1<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public sealed class B2<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public sealed class B3<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public sealed class B4<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public sealed class B5<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public sealed class B6<TMessage, TResponse> : Pass<TMessage, TResponse> where TMessage : IMessage;
public static class Setup
{
    private static readonly Type[] All = [typeof(B1<,>), typeof(B2<,>), typeof(B3<,>), typeof(B4<,>), typeof(B5<,>), typeof(B6<,>)];
    public static ServiceProvider Build(int behaviors)
    {
        IServiceCollection s = new ServiceCollection();
        s.AddMediator();
        foreach (var b in All.Take(behaviors)) s.Add(new(typeof(IPipelineBehavior<,>), b, ServiceLifetime.Singleton));
        return s.BuildServiceProvider();
    }
}
