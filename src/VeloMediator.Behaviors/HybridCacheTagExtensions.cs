using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;

namespace VeloMediator.Behaviors;

/// <summary>Makes stored responses invalid from your own code.</summary>
public static class HybridCacheTagExtensions
{
    /// <summary>
    /// Makes all responses with one of these tags invalid, as a command with <see cref="InvalidatesCacheAttribute"/> does. Use it for changes
    /// that no command makes, for example in a notification handler. Other servers with the same distributed cache follow within 5 seconds;
    /// <see cref="HybridCache.RemoveByTagAsync(string, CancellationToken)"/> alone may never reach them.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="tags">The tags.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>A task that ends when this server uses no old response any more.</returns>
    public static async Task InvalidateTagsAsync(this HybridCache cache, IEnumerable<string> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(tags);
        string[] all = [.. tags];
        foreach (var tag in all)
        {
            await TagStamps.Renew(tag, cache, cancellationToken).ConfigureAwait(false);
        }

        await cache.RemoveByTagAsync(all, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// HybridCache remembers for ever when a tag was last made invalid, so a server never notices that another one did it later
/// (dotnet/extensions#7411). So each tag has a stamp of its own: a random value in the shared cache, which every server reads again after a
/// few seconds. The stamps are a part of the key of a response. With a new stamp, nobody finds the old response any more.
/// </summary>
internal static class TagStamps
{
    // The stamp may be lost at any time. Then there is a new one, and the only damage is that the handlers run once more.
    private static readonly HybridCacheEntryOptions s_options = new() { Expiration = TimeSpan.FromDays(1), LocalCacheExpiration = TimeSpan.FromSeconds(5) };

    /// <summary>
    /// One server alone needs no stamps. HybridCache does not count the distributed cache in memory as a shared one, and without a shared one
    /// a stamp would be lost after a few seconds.
    /// </summary>
    public static bool AreNeeded(IDistributedCache? distributed)
        => distributed is not null && distributed.GetType().FullName != "Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache";

    public static async ValueTask<string> AddTo(string key, string[] tags, HybridCache cache, CancellationToken cancellationToken)
    {
        foreach (var tag in tags)
        {
            string stamp;
            try
            {
                stamp = await cache.GetOrCreateAsync<string>(KeyOf(tag), static _ => throw new MissingException(), s_options, null, cancellationToken).ConfigureAwait(false);
            }
            catch (MissingException)
            {
                // Not in the factory, because the cache would store that value in the background, perhaps over the newer one of another
                // server. Here it is stored before the handler reads anything, so what the handler reads is never older than the stamp.
                stamp = await Renew(tag, cache, cancellationToken).ConfigureAwait(false);
            }

            key = $"{key}|{stamp}";
        }

        return key;
    }

    public static async ValueTask<string> Renew(string tag, HybridCache cache, CancellationToken cancellationToken)
    {
        var stamp = Guid.NewGuid().ToString("N");
        await cache.SetAsync(KeyOf(tag), stamp, s_options, null, cancellationToken).ConfigureAwait(false);
        return stamp;
    }

    private static string KeyOf(string tag) => $"VeloMediator.Tag|{tag}";

    private sealed class MissingException : Exception;
}
