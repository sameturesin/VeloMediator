using System.Reflection;

namespace VeloMediator.Behaviors;

/// <summary>The answer of an <see cref="IPermissionChecker"/>.</summary>
public enum PermissionResult
{
    /// <summary>The caller does not have the permission.</summary>
    Denied = 0,

    /// <summary>Nobody is signed in.</summary>
    NotSignedIn = 1,

    /// <summary>The caller has the permission.</summary>
    Granted = 2,
}

/// <summary>Decides whether the current caller has a permission. The application implements it and registers it.</summary>
public interface IPermissionChecker
{
    /// <summary>Checks one permission.</summary>
    /// <param name="permission">The name from <see cref="RequirePermissionAttribute"/>.</param>
    /// <param name="request">The request, for rules that depend on its content.</param>
    /// <param name="cancellationToken">The token of the request.</param>
    /// <returns>The decision.</returns>
    ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken);
}

/// <summary>Lets a request through only when the caller has every permission of its <see cref="RequirePermissionAttribute"/>s.</summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="checker">The rules of the application.</param>
[Honors(typeof(RequirePermissionAttribute))]
public sealed class AuthorizationBehavior<TRequest, TResponse>(IPermissionChecker checker) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => Permissions<TRequest>.Needed.Length == 0 ? next.Invoke(request, cancellationToken) : Check(request, next, cancellationToken);

    private async ValueTask<TResponse> Check(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => await Permissions<TRequest>.Check(checker, request, cancellationToken).ConfigureAwait(false) is { } failure
            ? next.Fail(failure)
            : await next.Invoke(request, cancellationToken).ConfigureAwait(false);
}

/// <summary>
/// The same for stream queries. It checks once, before the first item. A stream has no response that could hold a failure, so it throws
/// <see cref="RequestFailedException"/>.
/// </summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="T">The type of the items.</typeparam>
/// <param name="checker">The rules of the application.</param>
[Honors(typeof(RequirePermissionAttribute))]
public sealed class StreamAuthorizationBehavior<TQuery, T>(IPermissionChecker checker) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    /// <inheritdoc />
    public IAsyncEnumerable<T> Handle(TQuery query, StreamPipeline<TQuery, T> next, CancellationToken cancellationToken)
        => Permissions<TQuery>.Needed.Length == 0 ? next.Invoke(query, cancellationToken) : Check(query, next, cancellationToken);

    private async IAsyncEnumerable<T> Check(TQuery query, StreamPipeline<TQuery, T> next, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (await Permissions<TQuery>.Check(checker, query!, cancellationToken).ConfigureAwait(false) is { } failure)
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
internal static class Permissions<TMessage>
{
    public static readonly string[] Needed = [.. typeof(TMessage).GetCustomAttributes<RequirePermissionAttribute>(inherit: true).Select(static a => a.Permission)];

    public static async ValueTask<Failure?> Check(IPermissionChecker checker, object message, CancellationToken cancellationToken)
    {
        foreach (var permission in Needed)
        {
            var result = await checker.Check(permission, message, cancellationToken).ConfigureAwait(false);
            if (result != PermissionResult.Granted)
            {
                return result == PermissionResult.NotSignedIn
                    ? new Failure(FailureKind.Unauthorized, "unauthorized", "Sign in first.")
                    : new Failure(FailureKind.Forbidden, "forbidden", "You are not allowed to do this.");
            }
        }

        return null;
    }
}
