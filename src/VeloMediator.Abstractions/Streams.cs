using System.ComponentModel;
using System.Diagnostics;

namespace VeloMediator;

/// <summary>A query that returns its items one by one, so that a large result never has to be in memory as a whole.</summary>
/// <typeparam name="T">The type of the items.</typeparam>
public interface IStreamQuery<T>;

/// <summary>Handles one type of stream query. The class may be <see langword="internal"/>.</summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// Write the method as an iterator and mark its token with <c>[EnumeratorCancellation]</c>, so that <c>WithCancellation</c> works too.
/// </remarks>
public interface IStreamQueryHandler<in TQuery, T>
    where TQuery : IStreamQuery<T>
{
    /// <summary>Handles the query.</summary>
    /// <param name="query">The query.</param>
    /// <param name="cancellationToken">Signals that the caller needs no more items.</param>
    /// <returns>The items.</returns>
    IAsyncEnumerable<T> Handle(TQuery query, CancellationToken cancellationToken);
}

/// <summary>Runs around the handler of a stream query.</summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
public interface IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    /// <summary>Runs the behavior.</summary>
    /// <param name="query">The query.</param>
    /// <param name="next">The rest of the pipeline.</param>
    /// <param name="cancellationToken">Signals that the caller needs no more items.</param>
    /// <returns>The items.</returns>
    IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken);
}

/// <summary>A stream pipeline seen by a caller that knows the item type only. Infrastructure of the VeloMediator runtime.</summary>
/// <typeparam name="T">The type of the items.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class StreamNode<T>
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="query">The query.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The items.</returns>
    public abstract IAsyncEnumerable<T> InvokeStream(IServiceProvider services, IStreamQuery<T> query, CancellationToken cancellationToken);
}

/// <summary>One step of a stream pipeline. Infrastructure of the VeloMediator runtime; not meant to be implemented by applications.</summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class StreamNode<TQuery, T> : StreamNode<T>
    where TQuery : IStreamQuery<T>
{
    /// <summary>Runs this step and those after it.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <param name="query">The query.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The items.</returns>
    public abstract IAsyncEnumerable<T> Invoke(IServiceProvider services, TQuery query, CancellationToken cancellationToken);

    /// <inheritdoc />
    [DebuggerStepThrough, StackTraceHidden]
    public sealed override IAsyncEnumerable<T> InvokeStream(IServiceProvider services, IStreamQuery<T> query, CancellationToken cancellationToken)
        => Invoke(services, (TQuery)query, cancellationToken);
}

/// <summary>The rest of the pipeline of a stream query: the behaviors that follow, then the handler.</summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
public readonly struct StreamPipeline<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    private readonly StreamNode<TQuery, T> _node;
    private readonly IServiceProvider _services;

    /// <summary>Used by the VeloMediator runtime. In a unit test use <see cref="From"/>.</summary>
    /// <param name="node">The next step.</param>
    /// <param name="services">The provider of the current scope.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public StreamPipeline(StreamNode<TQuery, T> node, IServiceProvider services) => (_node, _services) = (node, services);

    /// <summary>Runs the rest of the pipeline.</summary>
    /// <param name="query">The query to pass on.</param>
    /// <param name="cancellationToken">The token to pass on.</param>
    /// <returns>The items.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    public IAsyncEnumerable<T> Invoke(TQuery query, CancellationToken cancellationToken) => _node.Invoke(_services, query, cancellationToken);

    /// <summary>Creates a pipeline from a delegate, so that a unit test can call a behavior without a container.</summary>
    /// <param name="next">What to run in place of the rest of the pipeline.</param>
    /// <returns>A pipeline that calls <paramref name="next"/>.</returns>
#pragma warning disable CA1000 // The type arguments are always known where a behavior is tested.
    public static StreamPipeline<TQuery, T> From(Func<TQuery, CancellationToken, IAsyncEnumerable<T>> next)
#pragma warning restore CA1000
    {
        ArgumentNullException.ThrowIfNull(next);
        return new(new DelegateNode(next), EmptyServices.Instance);
    }

    private sealed class DelegateNode(Func<TQuery, CancellationToken, IAsyncEnumerable<T>> next) : StreamNode<TQuery, T>
    {
        public override IAsyncEnumerable<T> Invoke(IServiceProvider services, TQuery query, CancellationToken cancellationToken) => next(query, cancellationToken);
    }
}
