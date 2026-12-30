using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Behaviors;

namespace VeloMediator.AspNetCore.Tests;

public sealed class SignInTests
{
    private static ClaimsIdentity SignedIn(params (string Type, string Value)[] claims) => new(claims.Select(static c => new Claim(c.Type, c.Value)), "test");

    private static ClaimsIdentity Nobody(params (string Type, string Value)[] claims) => new(claims.Select(static c => new Claim(c.Type, c.Value)));

    private static T With<T>(Action<IServiceCollection> configure, params ClaimsIdentity[]? identities)
        where T : notnull
    {
        var services = new ServiceCollection().AddLogging();
        configure(services);
        var provider = services.BuildServiceProvider(validateScopes: true);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = identities is null ? null : new DefaultHttpContext { User = new ClaimsPrincipal(identities) };
        return provider.CreateScope().ServiceProvider.GetRequiredService<T>();
    }

    private static ValueTask<PermissionResult> Check(IPermissionChecker checker, string permission, object? request = null) => checker.Check(permission, request ?? new(), TestContext.Current.CancellationToken);

    [Fact]
    public void The_user_comes_from_the_usual_claims()
    {
        Assert.Equal("7", With<IRequestUser>(static s => s.AddHttpRequestUser(), SignedIn(("sub", "other"), (ClaimTypes.NameIdentifier, "7"))).UserId);
        Assert.Equal("8", With<IRequestUser>(static s => s.AddHttpRequestUser(), SignedIn((ClaimTypes.NameIdentifier, " "), ("sub", "8"))).UserId);
        Assert.Null(With<IRequestUser>(static s => s.AddHttpRequestUser(), SignedIn(("sub", "8"), ("tenant", "north"))).GroupId);
    }

    [Fact]
    public void The_claims_can_be_chosen()
    {
        var user = With<IRequestUser>(
            static s => s.AddHttpRequestUser(static o =>
            {
                o.UserIdClaims.Clear();
                o.UserIdClaims.Add("oid");
                o.GroupIdClaim = "tenant";
            }),
            SignedIn(("sub", "other"), ("oid", "7"), ("tenant", "north")));
        Assert.Equal(("7", "north"), (user.UserId, user.GroupId));
    }

    [Fact]
    public void Nobody_is_there_without_a_request_or_a_sign_in()
    {
        var outside = With<IRequestUser>(static s => s.AddHttpRequestUser(static o => o.GroupIdClaim = "tenant"), null);
        Assert.Equal((null, null), (outside.UserId, outside.GroupId));
        var unproved = With<IRequestUser>(static s => s.AddHttpRequestUser(static o => o.GroupIdClaim = "tenant"), Nobody(("sub", "7"), ("tenant", "north")));
        Assert.Equal((null, null), (unproved.UserId, unproved.GroupId));
    }

    [Fact]
    public void The_user_of_a_stored_message_takes_the_place_of_the_claims()
    {
        var user = Assert.IsAssignableFrom<IRestorableRequestUser>(With<IRequestUser>(static s => s.AddHttpRequestUser(static o => o.GroupIdClaim = "tenant"), null));
        user.Restore("7", "north");
        Assert.Equal(("7", "north"), (user.UserId, user.GroupId));
        user.Restore(null, "north");
        Assert.Equal((null, "north"), (user.UserId, user.GroupId));
    }

    [Fact]
    public void A_claim_that_nobody_proved_is_not_mixed_with_a_sign_in()
        => Assert.Equal("7", With<IRequestUser>(static s => s.AddHttpRequestUser(), Nobody((ClaimTypes.NameIdentifier, "admin")), SignedIn(("sub", "7"))).UserId);

    [Fact]
    public void A_user_without_an_identifier_is_an_error_and_not_nobody()
        => Assert.Contains("nameidentifier, sub", Assert.Throws<InvalidOperationException>(static () => With<IRequestUser>(static s => s.AddHttpRequestUser(), SignedIn(("name", "Ada"))).UserId).Message, StringComparison.Ordinal);

    [Fact]
    public async Task A_claim_grants_a_permission()
    {
        static void Claims(IServiceCollection s) => s.AddClaimPermissions();
        var checker = With<IPermissionChecker>(Claims, SignedIn(("permission", "orders.read"), ("permission", "orders.cancel"), ("role", "orders.delete")));
        Assert.Equal(PermissionResult.Granted, await Check(checker, "orders.cancel"));
        Assert.Equal(PermissionResult.Denied, await Check(checker, "orders.delete"));
        Assert.Equal(PermissionResult.Denied, await Check(checker, "Orders.Read"));
        Assert.Equal(PermissionResult.NotSignedIn, await Check(With<IPermissionChecker>(Claims, Nobody(("permission", "orders.read"))), "orders.read"));
        Assert.Equal(PermissionResult.Denied, await Check(With<IPermissionChecker>(Claims, SignedIn(), Nobody(("permission", "orders.read"))), "orders.read"));
        Assert.Equal(PermissionResult.NotSignedIn, await Check(With<IPermissionChecker>(Claims, null), "orders.read"));
        Assert.Equal(PermissionResult.Granted, await Check(With<IPermissionChecker>(static s => s.AddClaimPermissions("scope"), SignedIn(("scope", "orders.read"))), "orders.read"));
    }

    [Fact]
    public async Task A_policy_decides_and_sees_the_request()
    {
        static void Policies(IServiceCollection s) => s.AddPolicyPermissions().AddAuthorizationBuilder()
            .AddPolicy("small", static p => p.RequireAuthenticatedUser().RequireAssertion(static c => c.Resource is int and < 10))
            .AddPolicy("open", static p => p.RequireAssertion(static _ => true));
        var ada = With<IPermissionChecker>(Policies, SignedIn(("sub", "7")));
        Assert.Equal(PermissionResult.Granted, await Check(ada, "small", 1));
        Assert.Equal(PermissionResult.Denied, await Check(ada, "small", 11));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Check(ada, "misspelled"));
        var nobody = With<IPermissionChecker>(Policies, null);
        Assert.Equal(PermissionResult.NotSignedIn, await Check(nobody, "small", 1));
        Assert.Equal(PermissionResult.Granted, await Check(nobody, "open"));
    }

    [Fact]
    public void A_class_of_the_application_wins()
    {
        Assert.IsType<Own>(With<IRequestUser>(static s => s.AddScoped<IRequestUser, Own>().AddHttpRequestUser(), null));
        Assert.IsType<Own>(With<IPermissionChecker>(static s => s.AddScoped<IPermissionChecker, Own>().AddClaimPermissions().AddPolicyPermissions(), null));
    }

    private sealed class Own : IRequestUser, IPermissionChecker
    {
        public string? UserId => null;

        public string? GroupId => null;

        public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken) => new(PermissionResult.Denied);
    }
}
