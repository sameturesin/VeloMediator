using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using VeloMediator.Behaviors;

namespace VeloMediator.AspNetCore;

/// <summary>Connects the sign-in of ASP.NET Core with the behaviors.</summary>
public static class MediatorSignInExtensions
{
    /// <summary>
    /// Registers an <see cref="IRequestUser"/> that reads the claims of <see cref="HttpContext.User"/>. Outside of a web request, and when
    /// nobody is signed in, there is no user. The handlers of an outbox message see the user who caused it. An <see cref="IRequestUser"/> that is already registered stays.
    /// </summary>
    /// <remarks>
    /// A user who is signed in but has none of the claims is an <see cref="InvalidOperationException"/>. Without an identifier, two users
    /// would share their idempotency keys, and the audit would not know who it was.
    /// </remarks>
    /// <param name="services">The services.</param>
    /// <param name="configure">Chooses the claims.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddHttpRequestUser(this IServiceCollection services, Action<HttpRequestUserOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpContextAccessor();
        services.AddOptions<HttpRequestUserOptions>().Configure(o => configure?.Invoke(o));
        services.TryAddScoped<IRequestUser, HttpRequestUser>();
        return services;
    }

    /// <summary>
    /// Registers an <see cref="IPermissionChecker"/> that grants <c>[RequirePermission("orders.cancel")]</c> to a user with a claim that has
    /// this value. Upper and lower case are different. A checker that is already registered stays.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="claimType">The type of the claims. A user has one claim for each permission.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddClaimPermissions(this IServiceCollection services, string claimType = "permission")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimType);
        services.AddHttpContextAccessor();
        services.TryAddScoped<IPermissionChecker>(p => new ClaimChecker(p.GetRequiredService<IHttpContextAccessor>(), claimType));
        return services;
    }

    /// <summary>
    /// Registers an <see cref="IPermissionChecker"/> that takes the name in <c>[RequirePermission]</c> for the name of an authorization
    /// policy of ASP.NET Core. The request is the resource, so an <c>AuthorizationHandler</c> can look at its content. A name without a
    /// policy is an exception. A checker that is already registered stays.
    /// </summary>
    /// <param name="services">The services. Add the policies with <c>AddAuthorizationBuilder</c>.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddPolicyPermissions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpContextAccessor();
        services.AddAuthorization();
        services.TryAddScoped<IPermissionChecker, PolicyChecker>();
        return services;
    }

    /// <summary>Only what somebody has proved. The claims of an identity that is not signed in may come from anywhere.</summary>
    private static IEnumerable<ClaimsIdentity> SignedIn(HttpContext? context) => context?.User.Identities.Where(static i => i.IsAuthenticated) ?? [];

    private sealed class HttpRequestUser(IHttpContextAccessor accessor, IOptions<HttpRequestUserOptions> options) : IRestorableRequestUser
    {
        private (string? User, string? Group)? _restored;

        public string? UserId
        {
            get
            {
                if (_restored is { } restored)
                {
                    return restored.User;
                }

                var identities = SignedIn(accessor.HttpContext).ToArray();
                if (identities.Length == 0)
                {
                    return null;
                }

                foreach (var type in options.Value.UserIdClaims)
                {
                    if (Find(identities, type) is { } id)
                    {
                        return id;
                    }
                }

                throw new InvalidOperationException(
                    $"The user is signed in, but has no claim that says who it is. Looked for: {string.Join(", ", options.Value.UserIdClaims)}. Choose the claim with AddHttpRequestUser(o => o.UserIdClaims.Add(\"...\")).");
            }
        }

        public string? GroupId => _restored is { } restored ? restored.Group : options.Value.GroupIdClaim is { } type ? Find(SignedIn(accessor.HttpContext), type) : null;

        public void Restore(string? userId, string? groupId) => _restored = (userId, groupId);

        private static string? Find(IEnumerable<ClaimsIdentity> identities, string type)
            => identities.Select(i => i.FindFirst(type)?.Value).FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v));
    }

    private sealed class ClaimChecker(IHttpContextAccessor accessor, string claimType) : IPermissionChecker
    {
        public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
        {
            var identities = SignedIn(accessor.HttpContext).ToArray();
            return new(identities.Length == 0 ? PermissionResult.NotSignedIn
                : Array.Exists(identities, i => i.HasClaim(claimType, permission)) ? PermissionResult.Granted
                : PermissionResult.Denied);
        }
    }

    private sealed class PolicyChecker(IHttpContextAccessor accessor, IAuthorizationService authorization) : IPermissionChecker
    {
        public async ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken)
        {
            // The rules get the whole user, as everywhere in ASP.NET Core. A policy may also allow somebody who is not signed in.
            var user = accessor.HttpContext?.User ?? new ClaimsPrincipal(new ClaimsIdentity());
            return (await authorization.AuthorizeAsync(user, request, permission).ConfigureAwait(false)).Succeeded ? PermissionResult.Granted
                : SignedIn(accessor.HttpContext).Any() ? PermissionResult.Denied
                : PermissionResult.NotSignedIn;
        }
    }
}
