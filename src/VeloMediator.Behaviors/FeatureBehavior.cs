using System.Reflection;

namespace VeloMediator.Behaviors;

/// <summary>
/// Lets a request through only while every feature of its <see cref="RequireFeatureAttribute"/>s is on. Otherwise it fails with
/// <see cref="FailureKind.Unavailable"/> and the code <c>feature.off</c>.
/// </summary>
/// <remarks>
/// Add it before <see cref="ResilienceBehavior{TRequest,TResponse}"/>, which would repeat such a query, and before
/// <see cref="CachingBehavior{TRequest,TResponse}"/>, which would answer although the feature is off.
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="switches">The switches of the application.</param>
[Honors(typeof(RequireFeatureAttribute))]
public sealed class FeatureBehavior<TRequest, TResponse>(IFeatureSwitches switches) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => Features<TRequest>.Needed.Length == 0 ? next.Invoke(request, cancellationToken) : Check(request, next, cancellationToken);

    private async ValueTask<TResponse> Check(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => await Features<TRequest>.Check(switches, cancellationToken).ConfigureAwait(false) is { } failure
            ? next.Fail(failure)
            : await next.Invoke(request, cancellationToken).ConfigureAwait(false);
}

/// <summary>
/// The same for stream queries. It checks once, before the first item. A stream has no response that could hold a failure, so it throws
/// <see cref="RequestFailedException"/>.
/// </summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
/// <param name="switches">The switches of the application.</param>
[Honors(typeof(RequireFeatureAttribute))]
public sealed class StreamFeatureBehavior<TQuery, T>(IFeatureSwitches switches) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    /// <inheritdoc />
    public IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken)
        => Features<TQuery>.Needed.Length == 0 ? next.Invoke(query, cancellationToken) : Check(query, next, cancellationToken);

    private async IAsyncEnumerable<T> Check(TQuery query, StreamPipeline<TQuery, T> next, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (await Features<TQuery>.Check(switches, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            throw new RequestFailedException(failure);
        }

        await foreach (var item in next.Invoke(query, cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }
}

/// <summary>What the attributes of a message say. They never change, so they are read once.</summary>
internal static class Features<TMessage>
{
    public static readonly string[] Needed = [.. typeof(TMessage).GetCustomAttributes<RequireFeatureAttribute>(inherit: false).Select(static a => a.Feature)];

    public static async ValueTask<Failure?> Check(IFeatureSwitches switches, CancellationToken cancellationToken)
    {
        foreach (var feature in Needed)
        {
            if (!await switches.IsOn(feature, cancellationToken).ConfigureAwait(false))
            {
                return new Failure(FailureKind.Unavailable, "feature.off", "This feature is switched off at the moment.");
            }
        }

        return null;
    }
}
