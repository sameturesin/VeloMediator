using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>
/// Closes one open generic behavior over a request without <c>MakeGenericType</c>. The calls are generic virtual methods, which the
/// native AOT compiler can follow, so the behavior and the request may come from projects that do not know each other (ADR 0002).
/// Infrastructure for generated code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class BehaviorCloser
{
    /// <summary>Closes the behavior over a request, or returns null when it does not apply.</summary>
    /// <typeparam name="TRequest">The request.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="lifetime">The lifetime of the behavior.</param>
    /// <returns>The pipeline step, or null.</returns>
    public virtual BehaviorNode<TRequest, TResponse>? CloseRequest<TRequest, TResponse>(ServiceLifetime lifetime)
        where TRequest : IRequest<TResponse> => null;

    /// <summary>Closes the behavior over a command, or returns null when it does not apply.</summary>
    /// <typeparam name="TRequest">The command.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="lifetime">The lifetime of the behavior.</param>
    /// <returns>The pipeline step, or null.</returns>
    public virtual BehaviorNode<TRequest, TResponse>? CloseCommand<TRequest, TResponse>(ServiceLifetime lifetime)
        where TRequest : ICommand<TResponse> => CloseRequest<TRequest, TResponse>(lifetime);

    /// <summary>Closes the behavior over a query, or returns null when it does not apply.</summary>
    /// <typeparam name="TRequest">The query.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="lifetime">The lifetime of the behavior.</param>
    /// <returns>The pipeline step, or null.</returns>
    public virtual BehaviorNode<TRequest, TResponse>? CloseQuery<TRequest, TResponse>(ServiceLifetime lifetime)
        where TRequest : IQuery<TResponse> => CloseRequest<TRequest, TResponse>(lifetime);
}

/// <summary>
/// For behaviors with constraints that C# cannot repeat on a generic method: the generator decides for each request at compile time.
/// Infrastructure for generated code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ExplicitBehaviorCloser
{
    /// <summary>Closes the behavior over a request.</summary>
    /// <param name="request">The type of the request.</param>
    /// <param name="lifetime">The lifetime of the behavior.</param>
    /// <param name="node">The pipeline step, or null when the constraints exclude the request.</param>
    /// <returns>False when nothing was decided for this request.</returns>
    public abstract bool TryClose(Type request, ServiceLifetime lifetime, out object? node);
}

/// <summary>
/// How to close each behavior. These are facts about types, the same for every service provider; which behaviors run, and in what
/// order, belongs to the provider. Infrastructure for generated code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BehaviorCatalog
{
    private static readonly ConcurrentDictionary<Type, BehaviorCloser> Closers = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentQueue<ExplicitBehaviorCloser>> ExplicitClosers = new();

    /// <summary>Adds a behavior that is limited at most by the kind of the request.</summary>
    /// <param name="behaviorType">The open generic behavior.</param>
    /// <param name="closer">Closes it.</param>
    public static void Add(Type behaviorType, BehaviorCloser closer) => Closers.TryAdd(behaviorType, closer);

    /// <summary>Adds decisions for a behavior with other constraints. Several projects may contribute.</summary>
    /// <param name="behaviorType">The open generic behavior.</param>
    /// <param name="closer">Closes it.</param>
    public static void Add(Type behaviorType, ExplicitBehaviorCloser closer) => ExplicitClosers.GetOrAdd(behaviorType, static _ => new()).Enqueue(closer);

    internal static bool Contains(Type behaviorType) => Closers.ContainsKey(behaviorType) || ExplicitClosers.ContainsKey(behaviorType);

    internal static bool TryGetCloser(Type behaviorType, [NotNullWhen(true)] out BehaviorCloser? closer) => Closers.TryGetValue(behaviorType, out closer);

    internal static BehaviorNode<TRequest, TResponse>? CloseExplicit<TRequest, TResponse>(Type behaviorType, ServiceLifetime lifetime)
        where TRequest : IRequest<TResponse>
    {
        if (ExplicitClosers.TryGetValue(behaviorType, out var closers))
        {
            foreach (var closer in closers)
            {
                if (closer.TryClose(typeof(TRequest), lifetime, out var node))
                {
                    return (BehaviorNode<TRequest, TResponse>?)node;
                }
            }
        }

        // Never skipped silently: a missing validation or authorization behavior must not go unnoticed.
        throw new MediatorConfigurationException(
            $"The VeloMediator generator did not decide whether the behavior '{behaviorType}' applies to '{typeof(TRequest)}'. Add [ModuleBehavior(typeof(...))] with this behavior to the module that handles the request.");
    }
}
