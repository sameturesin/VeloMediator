using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Behaviors.Tests;

public sealed class AuthorizationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create() => new(static m => m.AddBehavior(typeof(AuthorizationBehavior<,>)).AddBehavior(typeof(StreamAuthorizationBehavior<,>)));

    [Fact]
    public async Task Every_permission_is_needed()
    {
        await using var app = Create();
        app.Permissions.Granted["orders.write"] = PermissionResult.Granted;
        var failure = (await app.Send(new Pay("x"), Token)).Failure!;
        Assert.Equal((FailureKind.Forbidden, "forbidden"), (failure.Kind, failure.Code));
        Assert.Equal(0, app.Script.Calls);
        app.Permissions.Granted["orders.pay"] = PermissionResult.Granted;
        Assert.Equal(1, (await app.Send(new Pay("x"), Token)).Value);
        Assert.All(app.Permissions.Asked, static a => Assert.Equal(new Pay("x"), a.Request));
    }

    [Fact]
    public async Task Nobody_signed_in_is_another_failure()
    {
        await using var app = Create();
        app.Permissions.Granted["orders.write"] = PermissionResult.NotSignedIn;
        var failure = (await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new Plain("x"), Token))).Failure;
        Assert.Equal((FailureKind.Unauthorized, "unauthorized"), (failure.Kind, failure.Code));
    }

    [Fact]
    public async Task A_request_without_permissions_asks_nobody()
    {
        await using var app = Create();
        Assert.Equal(1, (await app.Send(new GetPrice("x"), Token)).Value);
        Assert.Empty(app.Permissions.Asked);
    }

    [Fact]
    public async Task A_stream_is_checked_before_its_first_item()
    {
        await using var app = Create();
        await using var scope = app.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var error = await Assert.ThrowsAsync<RequestFailedException>(async () => await sender.Stream(new Export(2), Token).CountAsync(Token));
        Assert.Equal(FailureKind.Forbidden, error.Failure.Kind);
        Assert.Equal(0, app.Script.Calls);
        app.Permissions.Granted["orders.export"] = PermissionResult.Granted;
        Assert.Equal(2, await sender.Stream(new Export(2), Token).CountAsync(Token));
    }
}
