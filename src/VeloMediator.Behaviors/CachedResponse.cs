using System.ComponentModel;

namespace VeloMediator.Behaviors;

/// <summary>
/// What <see cref="CachingBehavior{TRequest,TResponse}"/> stores. Only somebody who writes a serializer for a distributed cache needs this type.
/// </summary>
/// <remarks>
/// It tells the cache that it may keep the object itself in memory. Without it, every read would deserialize a copy, and a result type
/// without a public constructor could not be cached at all.
/// </remarks>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="Response">The response.</param>
[ImmutableObject(true)]
public sealed record CachedResponse<TResponse>(TResponse Response);
