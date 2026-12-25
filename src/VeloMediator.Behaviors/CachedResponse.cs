using System.ComponentModel;

namespace VeloMediator.Behaviors;

/// <summary>
/// What <see cref="CachingBehavior{TRequest,TResponse}"/> stores. You need this type only for a serializer of your own or a JSON context for native AOT.
/// </summary>
/// <remarks>
/// It tells the cache that it may keep the object itself in memory. Otherwise every read would deserialize a copy, and a result type
/// that JSON cannot create would not work even in memory.
/// </remarks>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="Response">The response.</param>
[ImmutableObject(true)]
public sealed record CachedResponse<TResponse>(TResponse Response);
