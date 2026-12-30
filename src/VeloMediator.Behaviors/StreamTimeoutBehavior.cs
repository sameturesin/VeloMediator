using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;

namespace VeloMediator.Behaviors;

/// <summary>
/// Limits how long the caller of a stream query waits for the next item. A stream that is too slow is canceled and fails with a
/// <see cref="RequestFailedException"/> of the kind <see cref="FailureKind.Unavailable"/> and the code <c>timeout</c>, also after items were
/// returned.
/// </summary>
/// <remarks>The handler must respect its cancellation token. A stream is never repeated, because the caller has already received items.</remarks>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
/// <param name="options">The settings. <see cref="ResilienceAttribute.TimeoutSeconds"/> changes them for one query.</param>
/// <exception cref="InvalidOperationException">The <see cref="ResilienceAttribute"/> of the query asks for retries or for a named pipeline.</exception>
[Honors(typeof(ResilienceAttribute))]
public sealed class StreamTimeoutBehavior<TQuery, T>(IOptions<RequestResilienceOptions> options) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    private static readonly ResilienceAttribute? Attribute = typeof(TQuery).GetCustomAttribute<ResilienceAttribute>();

    /// <inheritdoc />
    public IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken)
    {
        if (Attribute is { Retries: > 0 } or { Pipeline: not null })
        {
            throw new InvalidOperationException($"'{typeof(TQuery)}' is a stream query, so [Resilience] can only limit its time. It cannot be repeated or use a named pipeline, because the caller has already received items.");
        }

        var timeout = Attribute is { TimeoutSeconds: > 0 } limited ? TimeSpan.FromSeconds(limited.TimeoutSeconds) : options.Value.StreamTimeout;
        return timeout == Timeout.InfiniteTimeSpan ? next.Invoke(query, cancellationToken) : Limit(query, next, timeout, cancellationToken);
    }

    private static async IAsyncEnumerable<T> Limit(TQuery query, StreamPipeline<TQuery, T> next, TimeSpan timeout, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var items = next.Invoke(query, limit.Token).GetAsyncEnumerator(limit.Token);
        await using (items.ConfigureAwait(false))
        {
            while (true)
            {
                limit.CancelAfter(timeout);
                try
                {
                    if (!await items.MoveNextAsync().ConfigureAwait(false))
                    {
                        yield break;
                    }
                }
                catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    throw new RequestFailedException(new Failure(FailureKind.Unavailable, "timeout", "The next item took too long."));
                }

                limit.CancelAfter(Timeout.InfiniteTimeSpan); // the caller may take its time
                yield return items.Current;
            }
        }
    }
}
