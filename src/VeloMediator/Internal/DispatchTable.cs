using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>
/// A class, and fields instead of properties here and in the other types that every application needs for its first message: each
/// property, and each collection of a struct, is one more method that the JIT has to compile while an application starts.
/// </summary>
internal sealed class BehaviorRegistration(Type behavior, ServiceLifetime lifetime)
{
    public readonly Type Behavior = behavior;

    public readonly ServiceLifetime Lifetime = lifetime;
}

/// <summary>Builds the pipeline of a request and says whether it may run without a scope.</summary>
internal delegate (PipelineNode<TResponse> First, bool AllSingleton) PipelineFactory<TResponse>(IReadOnlyList<BehaviorRegistration> behaviors);

/// <summary>
/// Maps each request type to its pipeline: an array used as a hash table with open addressing, keyed by the type handle. At most half
/// full, so a search always ends, and never changed after construction. It avoids the calls that a general dictionary makes on the
/// hottest path (ADR 0004).
/// </summary>
/// <remarks>One instance for each service provider. Nothing here is static.</remarks>
internal sealed class DispatchTable(IServiceProvider root, MediatorBuilder builder) : INotificationCatalog, IQueryCatalog
{
    private readonly BehaviorRegistration[] _behaviors = [.. builder.Behaviors];
    private readonly Lock _lock = new();
    private DispatchEntry?[]? _scoped;
    private DispatchEntry?[]? _root;

    /// <summary>The table for senders of this provider. The root provider has its own, in which every pipeline must be singleton.</summary>
    public DispatchEntry?[] For(IServiceProvider services)
        => ReferenceEquals(services, root) ? _root ?? Create(ref _root, isRoot: true) : _scoped ?? Create(ref _scoped, isRoot: false);

    IReadOnlyCollection<Type> INotificationCatalog.Notifications => [.. builder.Messages.Values.Where(static e => e.IsNotification).Select(static e => e.Message)];

    IReadOnlyDictionary<Type, Type> IQueryCatalog.Queries => builder.Messages.Values.Where(static e => e.Kind == "query").ToDictionary(static e => e.Message, static e => e.Response!);

    IReadOnlyList<NotificationListener> INotificationCatalog.ListenersOf(Type notification)
        => TryFind(_scoped ?? Create(ref _scoped, isRoot: false), notification)?.Listeners() ?? [];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DispatchEntry Find(DispatchEntry?[] table, object request)
    {
        var key = request.GetType().TypeHandle.Value;
        return table[IndexOf(key) & (table.Length - 1)] is { } entry && entry.Key == key ? entry : SearchOrThrow(table, request);
    }

    /// <summary>The row of a notification, or null when nobody listens.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DispatchEntry? TryFind(DispatchEntry?[] table, Type type)
    {
        var key = type.TypeHandle.Value;
        return table[IndexOf(key) & (table.Length - 1)] is { } entry && entry.Key == key ? entry : Search(table, type);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DispatchEntry SearchOrThrow(DispatchEntry?[] table, object request) => Search(table, request.GetType()) ?? throw Unknown(request.GetType());

    private static DispatchEntry? Search(DispatchEntry?[] table, Type type)
    {
        var key = type.TypeHandle.Value;
        for (var index = IndexOf(key); table[index & (table.Length - 1)] is { } entry; index++)
        {
            if (entry.Key == key)
            {
                return entry;
            }
        }

        return null;
    }

    private static MediatorConfigurationException Unknown(Type type) => new($"No handler is registered for '{type}'. Add the module of its handler with AddModule.");

    // Type handles are aligned addresses. The multiplication moves their differences into the upper half.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IndexOf(nint key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 33);

    private DispatchEntry?[] Create(ref DispatchEntry?[]? table, bool isRoot)
    {
        lock (_lock)
        {
            if (table is null)
            {
                var slots = new DispatchEntry?[SizeOf(builder.Messages.Values)];
                foreach (var template in builder.Messages.Values)
                {
                    var index = IndexOf(template.Key);
                    while (slots[index & (slots.Length - 1)] is not null)
                    {
                        index++;
                    }

                    slots[index & (slots.Length - 1)] = template.Create(_behaviors, isRoot);
                }

                Volatile.Write(ref table, slots);
            }

            return table;
        }
    }

    /// <summary>
    /// A size at which as few messages as possible share a place, because a message in the place of another one costs a longer search on
    /// every send. An application of ordinary size gets a table without any. The table holds only references, so it may be generous.
    /// </summary>
    private static int SizeOf(Dictionary<Type, DispatchEntry>.ValueCollection messages)
    {
        var smallest = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(messages.Count, 1) * 2);
        var (best, fewest) = (smallest, int.MaxValue);
        for (var size = smallest; size <= Math.Max(smallest * 2, 1024) && fewest > 0; size *= 2)
        {
            var taken = new bool[size];
            var shared = 0;
            foreach (var message in messages)
            {
                ref var place = ref taken[IndexOf(message.Key) & (size - 1)];
                shared += place ? 1 : 0;
                place = true;
            }

            if (shared < fewest)
            {
                (best, fewest) = (size, shared);
            }
        }

        return best;
    }
}

/// <summary>A row of the table: one message type and its pipeline.</summary>
internal abstract class DispatchEntry(Type message, string kind)
{
    public readonly nint Key = message.TypeHandle.Value;

    public readonly Type Message = message;

    /// <summary>What telemetry calls this kind of message.</summary>
    public readonly string Kind = kind;

    /// <summary>The names of the message for telemetry, made when somebody listens.</summary>
    public string ShortName => field ??= TypeNames.Short(Message);

    public string FullName => field ??= TypeNames.Full(Message);

    public virtual bool IsNotification => false;

    /// <summary>The type of the response of a request, or null.</summary>
    public virtual Type? Response => null;

    /// <summary>The handlers of a notification, each on its own.</summary>
    public virtual IReadOnlyList<NotificationListener> Listeners() => [];

    /// <summary>Creates the row for a provider. The rows of the builder are only templates, because a service collection may be built twice.</summary>
    public abstract DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot);

    public virtual ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken)
        => throw new ArgumentException($"'{Message}' is not a request. Use Publish for a notification and Stream for a stream query.", nameof(request));

    public virtual ValueTask PublishObject(IServiceProvider services, object notification, CancellationToken cancellationToken)
        => throw new ArgumentException($"'{Message}' is not a notification.", nameof(notification));

    [DoesNotReturn]
    protected void ThrowNeedsScope() => throw new InvalidOperationException(
        $"'{Message}' was sent from the root service provider, but its handler or one of its behaviors is not a singleton. Create a scope and resolve the mediator from it.");
}

/// <summary>Sealed, so that the cast from <see cref="DispatchEntry"/> on the hottest path is a single comparison.</summary>
internal sealed class DispatchEntry<TResponse>(Type request, string kind, PipelineFactory<TResponse> build, BehaviorRegistration[] behaviors, bool isRoot) : DispatchEntry(request, kind)
{
    private readonly Lock _lock = new();
    private PipelineNode<TResponse>? _first;

    public override Type Response => typeof(TResponse);

    /// <summary>The first step of the pipeline. Built on the first send.</summary>
    public PipelineNode<TResponse> First
    {
        [DebuggerStepThrough, StackTraceHidden]
        get => _first ?? Build();
    }

    public override DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot) => new DispatchEntry<TResponse>(Message, Kind, build, behaviors, isRoot);

    [DebuggerStepThrough, StackTraceHidden]
    public override ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken)
        => First.InvokeObject(services, request, cancellationToken);

    // An exception is not kept, so the next send tries again.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private PipelineNode<TResponse> Build()
    {
        lock (_lock)
        {
            if (_first is null)
            {
                var (first, allSingleton) = build(behaviors);
                if (isRoot && !allSingleton)
                {
                    ThrowNeedsScope();
                }

                Volatile.Write(ref _first, first);
            }

            return _first;
        }
    }
}
