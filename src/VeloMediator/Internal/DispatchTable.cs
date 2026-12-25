using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

internal readonly record struct BehaviorRegistration(Type Behavior, ServiceLifetime Lifetime);

/// <summary>Builds the pipeline of a request and says whether it may run without a scope.</summary>
internal delegate (PipelineNode<TResponse> First, bool AllSingleton) PipelineFactory<TResponse>(IReadOnlyList<BehaviorRegistration> behaviors);

/// <summary>
/// Maps each request type to its pipeline: an array used as a hash table with open addressing, keyed by the type handle. At most half
/// full, so a search always ends, and never changed after construction. It avoids the calls that a general dictionary makes on the
/// hottest path (ADR 0004).
/// </summary>
/// <remarks>One instance for each service provider. Nothing here is static.</remarks>
internal sealed class DispatchTable(IServiceProvider root, MediatorBuilder builder)
{
    private readonly BehaviorRegistration[] _behaviors = [.. builder.Behaviors];
    private readonly Lock _lock = new();
    private DispatchEntry?[]? _scoped;
    private DispatchEntry?[]? _root;

    /// <summary>The table for senders of this provider. The root provider has its own, in which every pipeline must be singleton.</summary>
    public DispatchEntry?[] For(IServiceProvider services)
        => ReferenceEquals(services, root) ? _root ?? Create(ref _root, isRoot: true) : _scoped ?? Create(ref _scoped, isRoot: false);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DispatchEntry Find(DispatchEntry?[] table, object request)
    {
        var key = request.GetType().TypeHandle.Value;
        return table[IndexOf(key) & (table.Length - 1)] is { } entry && entry.Key == key ? entry : Search(table, request.GetType());
    }

    private static DispatchEntry Search(DispatchEntry?[] table, Type type)
    {
        var key = type.TypeHandle.Value;
        for (var index = IndexOf(key); table[index & (table.Length - 1)] is { } entry; index++)
        {
            if (entry.Key == key)
            {
                return entry;
            }
        }

        throw new MediatorConfigurationException($"No handler is registered for '{type}'. Add the module of its handler with AddModule.");
    }

    // Type handles are aligned addresses. The multiplication moves their differences into the upper half.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IndexOf(nint key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 33);

    private DispatchEntry?[] Create(ref DispatchEntry?[]? table, bool isRoot)
    {
        lock (_lock)
        {
            if (table is null)
            {
                var slots = new DispatchEntry?[BitOperations.RoundUpToPowerOf2((uint)Math.Max(builder.Requests.Count, 1) * 2)];
                foreach (var template in builder.Requests.Values)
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
}

/// <summary>A row of the table: one request type and its pipeline.</summary>
internal abstract class DispatchEntry(Type request)
{
    public readonly nint Key = request.TypeHandle.Value;

    protected Type Request => request;

    /// <summary>Creates the row for a provider. The rows of the builder are only templates, because a service collection may be built twice.</summary>
    public abstract DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot);

    public abstract ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken);
}

/// <summary>Sealed, so that the cast from <see cref="DispatchEntry"/> on the hottest path is a single comparison.</summary>
internal sealed class DispatchEntry<TResponse>(Type request, PipelineFactory<TResponse> build, BehaviorRegistration[] behaviors, bool isRoot) : DispatchEntry(request)
{
    private readonly Lock _lock = new();
    private PipelineNode<TResponse>? _first;

    /// <summary>The first step of the pipeline. Built on the first send.</summary>
    public PipelineNode<TResponse> First
    {
        [DebuggerStepThrough, StackTraceHidden]
        get => _first ?? Build();
    }

    public override DispatchEntry Create(BehaviorRegistration[] behaviors, bool isRoot) => new DispatchEntry<TResponse>(Request, build, behaviors, isRoot);

    [DebuggerStepThrough, StackTraceHidden]
    public override ValueTask<object?> InvokeObject(IServiceProvider services, object request, CancellationToken cancellationToken)
        => First.InvokeObject(services, request, cancellationToken);

    // An exception is not kept, so the next send tries again.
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

    [DoesNotReturn]
    private void ThrowNeedsScope() => throw new InvalidOperationException(
        $"'{Request}' was sent from the root service provider, but its handler or one of its behaviors is not a singleton. Create a scope and resolve ISender from it.");
}
