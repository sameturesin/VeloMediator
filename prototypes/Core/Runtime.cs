using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator;

/// <summary>
/// Closes one open generic behavior over a message, without MakeGenericType: the calls are generic virtual methods,
/// which the native AOT compiler can follow. A module can therefore pass its internal messages to a behavior that it
/// has never heard of, and the host never needs to name the message.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class BehaviorCloser
{
    public virtual BehaviorSlot<TRequest, TResponse>? CloseRequest<TRequest, TResponse>(bool singleton) where TRequest : IRequest<TResponse> => null;
    public virtual BehaviorSlot<TRequest, TResponse>? CloseCommand<TRequest, TResponse>(bool singleton) where TRequest : ICommand<TResponse> => CloseRequest<TRequest, TResponse>(singleton);
    public virtual BehaviorSlot<TRequest, TResponse>? CloseQuery<TRequest, TResponse>(bool singleton) where TRequest : IQuery<TResponse> => CloseRequest<TRequest, TResponse>(singleton);
}

/// <summary>For behaviors whose constraints C# cannot repeat on a generic method: one entry for each message, decided at compile time.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ExplicitBehaviorCloser
{
    /// <returns>false when this closer knows nothing about the message; true with a null slot when the constraints exclude it.</returns>
    public abstract bool TryClose(Type request, bool singleton, out object? slot);
}

/// <summary>Holds facts about types only (how to close a behavior). Which behaviors run, and in what order, is per provider.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BehaviorCatalog
{
    private static readonly ConcurrentDictionary<Type, BehaviorCloser> Generic = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentBag<ExplicitBehaviorCloser>> Explicit = new();
    public static void Add(Type behavior, BehaviorCloser closer) => Generic.TryAdd(behavior, closer);
    public static void Add(Type behavior, ExplicitBehaviorCloser closer) => Explicit.GetOrAdd(behavior, static _ => []).Add(closer);

    internal static BehaviorSlot<TRequest, TResponse>? CloseExplicit<TRequest, TResponse>(Type behavior, bool singleton) where TRequest : IRequest<TResponse>
    {
        if (Explicit.TryGetValue(behavior, out var closers))
            foreach (var closer in closers)
                if (closer.TryClose(typeof(TRequest), singleton, out var slot)) return (BehaviorSlot<TRequest, TResponse>?)slot;
        throw new MediatorConfigurationException(
            $"Behavior '{behavior}' was added, but the VeloMediator generator did not decide whether it applies to '{typeof(TRequest)}'. " +
            "Pass a typeof(...) literal to AddBehavior, or declare [ModuleBehavior] on the module that owns the message.");
    }

    internal static bool TryGetGeneric(Type behavior, [NotNullWhen(true)] out BehaviorCloser? closer) => Generic.TryGetValue(behavior, out closer);
}

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class BehaviorSlot<TRequest, TResponse> : PipelineNode<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    private IPipelineBehavior<TRequest, TResponse>? _singleton; // belongs to one provider, set only after successful construction
    internal PipelineNode<TRequest, TResponse> Next { get; set; } = null!;
    internal abstract bool IsSingleton { get; }
    internal abstract void Register(IServiceCollection services);
    internal abstract IPipelineBehavior<TRequest, TResponse> Resolve(IServiceProvider services);

    [DebuggerStepThrough, StackTraceHidden]
    internal sealed override ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken ct)
        => (_singleton ?? Get(services)).Handle(request, new(Next, services), ct);

    [StackTraceHidden]
    private IPipelineBehavior<TRequest, TResponse> Get(IServiceProvider services)
    {
        var behavior = Resolve(services);
        if (IsSingleton) _singleton = behavior;
        return behavior;
    }
}

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BehaviorSlot<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(bool singleton)
    : BehaviorSlot<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TBehavior : class, IPipelineBehavior<TRequest, TResponse>
{
    internal override bool IsSingleton => singleton;
    internal override void Register(IServiceCollection services)
        => services.Add(new ServiceDescriptor(typeof(TBehavior), typeof(TBehavior), singleton ? ServiceLifetime.Singleton : ServiceLifetime.Scoped));
    internal override IPipelineBehavior<TRequest, TResponse> Resolve(IServiceProvider services) => services.GetRequiredService<TBehavior>();
}

internal sealed class HandlerNode<TRequest, TResponse, THandler>(bool singleton) : PipelineNode<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where THandler : class, IRequestHandler<TRequest, TResponse>
{
    private IRequestHandler<TRequest, TResponse>? _singleton;

    [DebuggerStepThrough, StackTraceHidden]
    internal override ValueTask<TResponse> Invoke(IServiceProvider services, TRequest request, CancellationToken ct) => (_singleton ?? Get(services)).Handle(request, ct);

    [StackTraceHidden]
    private THandler Get(IServiceProvider services)
    {
        var handler = services.GetRequiredService<THandler>();
        if (singleton) _singleton = handler;
        return handler;
    }
}

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class RequestDispatcher;

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class RequestDispatcher<TResponse> : RequestDispatcher
{
    internal abstract ValueTask<TResponse> Dispatch(IRequest<TResponse> request, IServiceProvider services, bool isRoot, CancellationToken ct);
}

internal sealed class RequestDispatcher<TRequest, TResponse, THandler> : RequestDispatcher<TResponse>
    where TRequest : IRequest<TResponse>
    where THandler : class, IRequestHandler<TRequest, TResponse>
{
    private readonly PipelineNode<TRequest, TResponse> _first;
    private readonly bool _allSingleton;

    public RequestDispatcher(BehaviorSlot<TRequest, TResponse>[] behaviors, bool singletonHandler)
    {
        _allSingleton = singletonHandler && Array.TrueForAll(behaviors, static b => b.IsSingleton);
        PipelineNode<TRequest, TResponse> next = new HandlerNode<TRequest, TResponse, THandler>(singletonHandler);
        for (var i = behaviors.Length - 1; i >= 0; i--) { behaviors[i].Next = next; next = behaviors[i]; }
        _first = next;
    }

    [DebuggerStepThrough, StackTraceHidden]
    internal override ValueTask<TResponse> Dispatch(IRequest<TResponse> request, IServiceProvider services, bool isRoot, CancellationToken ct)
    {
        if (isRoot && !_allSingleton) ThrowRoot();
        return _first.Invoke(services, (TRequest)request, ct);
    }

    [DoesNotReturn]
    private static void ThrowRoot() => throw new InvalidOperationException(
        $"'{typeof(TRequest)}' has a scoped handler or behavior but was sent from the root service provider. Create a scope and resolve ISender from it.");
}

internal sealed class RequestEntry(Type request, Func<IReadOnlyList<BehaviorRegistration>, RequestDispatcher> create)
{
    private RequestDispatcher? _dispatcher;
    public Type Request => request;
    // No Lazy<T>: it would cache an exception. A lost race only discards one equivalent object.
    public RequestDispatcher Get(IReadOnlyList<BehaviorRegistration> behaviors)
        => _dispatcher ?? Interlocked.CompareExchange(ref _dispatcher, create(behaviors), null) ?? _dispatcher;
}

internal readonly record struct BehaviorRegistration(Type Behavior, bool Singleton);

internal sealed class DispatchTable
{
    private readonly FrozenDictionary<Type, RequestEntry> _entries;
    private RequestEntry?[] _byIndex = [];
    private readonly BehaviorRegistration[] _behaviors;
    private readonly IServiceProvider _root;

    // Resolved as a singleton, so the injected provider is the root one.
    public DispatchTable(IServiceProvider root, MediatorBuilder builder)
    {
        _root = root;
        _behaviors = [.. builder.Behaviors];
        _entries = builder.Requests.ToFrozenDictionary(static e => e.Key, static e => new RequestEntry(e.Key, e.Value));
    }

    public bool IsRoot(IServiceProvider services) => ReferenceEquals(services, _root);

    // Only for the interceptor experiment: the static index is a fact about the type, the array belongs to the provider.
    public RequestDispatcher GetByIndex(int index, Type request)
    {
        var entries = _byIndex;
        return (uint)index < (uint)entries.Length && entries[index] is { } entry ? entry.Get(_behaviors) : AddIndex(index, request);
    }

    private RequestDispatcher AddIndex(int index, Type request)
    {
        var dispatcher = Get(request);
        lock (_entries)
        {
            var copy = new RequestEntry?[Math.Max(_byIndex.Length, index + 1)];
            _byIndex.CopyTo(copy, 0);
            copy[index] = _entries[request];
            _byIndex = copy;
        }
        return dispatcher;
    }

    public RequestDispatcher Get(Type request)
        => _entries.TryGetValue(request, out var entry) ? entry.Get(_behaviors) : throw new MediatorConfigurationException($"No handler is registered for '{request}'.");
}

internal sealed class Mediator : ISender
{
    private readonly IServiceProvider _services;
    private readonly DispatchTable _table;
    private readonly bool _isRoot;

    public Mediator(IServiceProvider services, DispatchTable table)
        => (_services, _table, _isRoot) = (services, table, table.IsRoot(services));

    internal ValueTask<TResponse> SendIndexed<TResponse>(IRequest<TResponse> request, int index, CancellationToken ct)
        => ((RequestDispatcher<TResponse>)_table.GetByIndex(index, request.GetType())).Dispatch(request, _services, _isRoot, ct);

    [DebuggerStepThrough, StackTraceHidden]
    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ((RequestDispatcher<TResponse>)_table.Get(request.GetType())).Dispatch(request, _services, _isRoot, cancellationToken);
    }
}

/// <summary>What an interceptor would call. A sender that is not ours, such as a test double, is always called normally.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class InterceptedSend
{
    private static int _next = -1;
    private static class Index<TRequest> { public static readonly int Value = Interlocked.Increment(ref _next); }

    public static ValueTask<TResponse> Send<TRequest, TResponse>(ISender sender, TRequest request, CancellationToken ct = default) where TRequest : IRequest<TResponse>
        => sender is Mediator m ? m.SendIndexed<TResponse>(request, Index<TRequest>.Value, ct) : sender.Send(request, ct);
}

public sealed class MediatorBuilder(IServiceCollection services)
{
    internal Dictionary<Type, Func<IReadOnlyList<BehaviorRegistration>, RequestDispatcher>> Requests { get; } = [];
    internal List<BehaviorRegistration> Behaviors { get; } = [];

    private readonly List<Action> _closedRegistrations = [];
    internal void Complete() { foreach (var register in _closedRegistrations) register(); }

    public MediatorBuilder AddModule<TModule>() where TModule : IMediatorModule { TModule.Register(this); return this; }

    public MediatorBuilder AddBehavior(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type openBehavior, ServiceLifetime lifetime = ServiceLifetime.Scoped)
    {
        services.Add(new ServiceDescriptor(openBehavior, openBehavior, lifetime));
        Behaviors.Add(new(openBehavior, lifetime == ServiceLifetime.Singleton));
        return this;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddRequest<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime)
        where TRequest : IRequest<TResponse> where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>(lifetime, static (c, s) => c.CloseRequest<TRequest, TResponse>(s));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddCommand<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime)
        where TRequest : ICommand<TResponse> where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>(lifetime, static (c, s) => c.CloseCommand<TRequest, TResponse>(s));

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddQuery<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(ServiceLifetime lifetime)
        where TRequest : IQuery<TResponse> where THandler : class, IRequestHandler<TRequest, TResponse>
        => Add<TRequest, TResponse, THandler>(lifetime, static (c, s) => c.CloseQuery<TRequest, TResponse>(s));

    private void Add<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        ServiceLifetime lifetime, Func<BehaviorCloser, bool, BehaviorSlot<TRequest, TResponse>?> close)
        where TRequest : IRequest<TResponse> where THandler : class, IRequestHandler<TRequest, TResponse>
    {
        services.Add(new ServiceDescriptor(typeof(THandler), typeof(THandler), lifetime));
        var singleton = lifetime == ServiceLifetime.Singleton;
        if (!Requests.TryAdd(typeof(TRequest), behaviors => new RequestDispatcher<TRequest, TResponse, THandler>(Slots(behaviors), singleton)))
            throw new MediatorConfigurationException($"More than one handler is registered for '{typeof(TRequest)}'.");

        // The container refuses to close an open generic over a value type when dynamic code is unavailable (native AOT),
        // so those few closed types are registered explicitly. All others use the single open generic registration.
        if (typeof(TResponse).IsValueType || typeof(TRequest).IsValueType)
            _closedRegistrations.Add(() => { foreach (var slot in Slots(Behaviors)) slot.Register(services); });

        BehaviorSlot<TRequest, TResponse>[] Slots(IReadOnlyList<BehaviorRegistration> behaviors)
        {
            var slots = new List<BehaviorSlot<TRequest, TResponse>>(behaviors.Count);
            foreach (var b in behaviors)
            {
                var slot = BehaviorCatalog.TryGetGeneric(b.Behavior, out var closer)
                    ? close(closer, b.Singleton)
                    : BehaviorCatalog.CloseExplicit<TRequest, TResponse>(b.Behavior, b.Singleton);
                if (slot is not null) slots.Add(slot);
            }
            return [.. slots];
        }
    }
}

public static class MediatorServiceCollectionExtensions
{
    public static IServiceCollection AddMediator(this IServiceCollection services, Action<MediatorBuilder> configure)
    {
        var builder = new MediatorBuilder(services);
        configure(builder);
        builder.Complete();
        services.AddSingleton(sp => new DispatchTable(sp.GetRequiredService<IServiceProvider>(), builder));
        services.AddTransient<ISender>(static sp => new Mediator(sp, sp.GetRequiredService<DispatchTable>()));
        return services;
    }
}
