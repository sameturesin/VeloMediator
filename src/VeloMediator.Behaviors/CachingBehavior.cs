using System.Reflection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;

namespace VeloMediator.Behaviors;

/// <summary>The log category of <see cref="CachingBehavior{TRequest,TResponse}"/>.</summary>
public sealed class CacheLog
{
    private CacheLog()
    {
    }
}

/// <summary>
/// Caches the responses of queries with <see cref="CachedAttribute"/> in the <see cref="HybridCache"/> of the application, and makes
/// them invalid after commands with <see cref="InvalidatesCacheAttribute"/> or <see cref="ICacheTags"/>. Add it after authorization.
/// </summary>
/// <remarks>
/// In memory, all callers get the same object, so a response must not be changed after it was returned. HybridCache serializes every
/// response, also without a distributed cache, because it checks the size. It writes a <see cref="CachedResponse{TResponse}"/>, by default as JSON.
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="cache">The cache. Register it with <c>AddHybridCache</c>.</param>
/// <param name="logger">The logger.</param>
/// <param name="user">Whose responses these are. Needed only for the scopes <see cref="CacheScope.User"/> and <see cref="CacheScope.Group"/>.</param>
/// <param name="transaction">
/// The transaction of the scope. While it is open, queries run without the cache, and responses become invalid after the commit.
/// </param>
/// <param name="distributed">The cache that several servers share, if there is one. Only its presence matters here.</param>
[Honors(typeof(CachedAttribute)), Honors(typeof(InvalidatesCacheAttribute))]
public sealed partial class CachingBehavior<TRequest, TResponse>(HybridCache cache, ILogger<CacheLog> logger, IRequestUser? user = null, ICurrentTransaction? transaction = null, IDistributedCache? distributed = null) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        if (request is IQuery<TResponse>)
        {
            // Inside a transaction, a stored response could be older than the changes of this command, and a new one could be taken back.
            return CachePolicy<TRequest>.Cached is { } cached && transaction is not { IsOpen: true } ? Read(cached, request, next, cancellationToken) : next.Invoke(request, cancellationToken);
        }

        return CachePolicy<TRequest>.Invalidated.Length > 0 || request is ICacheTags ? Change(request, next, cancellationToken) : next.Invoke(request, cancellationToken);
    }

    private async ValueTask<TResponse> Read(CachedAttribute cached, TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        if (Owner(cached.Scope) is not { } owner)
        {
            // Nobody is signed in, or the user has no group. A shared entry for all of them could show data to the wrong person.
            return await next.Invoke(request, cancellationToken).ConfigureAwait(false);
        }

        var content = request is ICacheKey k ? k.CacheKey : throw new InvalidOperationException($"'{typeof(TRequest)}' has [Cached] but does not implement ICacheKey.");

        // The length keeps "a" + "b|c" and "a|b" + "c" apart.
        var key = $"{RequestName<TRequest>.Full}|{cached.Scope}|{owner.Length}|{owner}|{content}";
        string[] tags = request is ICacheTags t ? [.. cached.Tags, .. t.CacheTags] : cached.Tags;
        if (tags.Length > 0 && TagStamps.AreNeeded(distributed))
        {
            key = await TagStamps.AddTo(key, tags, cache, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var call = new Call(request, next, cancellationToken);

            // The cache lets several callers wait for one handler. With a token it would go on running the handler after the first
            // caller has left, on a DbContext that is disposed by then. So it gets none, and the waiting is done here.
            var reading = cache.GetOrCreateAsync(key, call, static (c, _) => c.Run(), CachePolicy<TRequest>.Options, tags, CancellationToken.None);
            if (reading.IsCompletedSuccessfully)
            {
                return reading.Result.Response;
            }

            var task = reading.AsTask();
            try
            {
                return (await task.WaitAsync(cancellationToken).ConfigureAwait(false)).Response;
            }
            catch (NotStoredException e)
            {
                return e.Response;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (!call.TryAbandon())
                {
                    await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // the scope must live until the handler ends
                }

                throw;
            }
            catch (OperationCanceledException) when (!call.HasRun)
            {
                // The caller that ran the handler has left. Somebody else has to run it.
            }
        }
    }

    private async ValueTask<TResponse> Change(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        var response = await next.Invoke(request, cancellationToken).ConfigureAwait(false);
        if (Outcome.FailureOf(response) is null)
        {
            string[] tags = request is ICacheTags t ? [.. CachePolicy<TRequest>.Invalidated, .. t.CacheTags] : CachePolicy<TRequest>.Invalidated;
            if (transaction is { IsOpen: true })
            {
                // Now, another request could read the old data and store it again.
                transaction.AfterCommit(() => Forget(tags));
            }
            else
            {
                await Forget(tags).ConfigureAwait(false);
            }
        }

        return response;
    }

    private async Task Forget(string[] tags)
    {
        try
        {
            await cache.InvalidateTagsAsync(tags, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The command has already happened. Reporting a failure would invite the caller to do it again.
        catch (Exception e)
#pragma warning restore CA1031
        {
            LogStale(logger, e, RequestName<TRequest>.Short);
        }
    }

    private string? Owner(CacheScope scope)
    {
        if (scope == CacheScope.Everyone)
        {
            return "";
        }

        var current = user ?? throw new InvalidOperationException($"'{typeof(TRequest)}' is cached for each {scope}. Register a service for IRequestUser.");
        return scope == CacheScope.User ? current.UserId : current.GroupId;
    }

    [LoggerMessage(1, LogLevel.Error, "{Request} succeeded, but the cache could not be told. Old responses may be used until they expire.")]
    private static partial void LogStale(ILogger logger, Exception exception, string request);

    /// <summary>One attempt to run the handler. Either the cache starts it, or its caller gives up first; never both.</summary>
    private sealed class Call(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        private int _state;

        public bool HasRun => Volatile.Read(ref _state) == 1;

        public bool TryAbandon() => Interlocked.CompareExchange(ref _state, 2, 0) == 0;

        public async ValueTask<CachedResponse<TResponse>> Run()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
            {
                throw new OperationCanceledException();
            }

            var response = await next.Invoke(request, cancellationToken).ConfigureAwait(false);

            // An exception is the only way to tell the cache not to store something, while others who wait still get the answer.
            return Outcome.FailureOf(response) is null ? new(response) : throw new NotStoredException(response);
        }
    }

    private sealed class NotStoredException(TResponse response) : Exception
    {
        public TResponse Response { get; } = response;
    }
}

/// <summary>What the attributes of a message say. They never change, so they are read once.</summary>
internal static class CachePolicy<TMessage>
{
    public static readonly CachedAttribute? Cached = typeof(TMessage).GetCustomAttribute<CachedAttribute>();

    public static readonly string[] Invalidated = typeof(TMessage).GetCustomAttribute<InvalidatesCacheAttribute>()?.Tags ?? [];

    public static readonly HybridCacheEntryOptions? Options = Cached is { ExpirationSeconds: > 0 } or { LocalExpirationSeconds: > 0 }
        ? new() { Expiration = Seconds(Cached.ExpirationSeconds), LocalCacheExpiration = Seconds(Cached.LocalExpirationSeconds) }
        : null;

    private static TimeSpan? Seconds(int value) => value > 0 ? TimeSpan.FromSeconds(value) : null;
}
