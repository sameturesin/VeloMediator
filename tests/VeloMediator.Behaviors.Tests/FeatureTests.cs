using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Behaviors.Tests;

public sealed class FeatureTests
{
    private readonly Switches _switches = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private App Create() => new(static m => m.AddBehavior(typeof(FeatureBehavior<,>)).AddBehavior(typeof(StreamFeatureBehavior<,>)), s => s.AddSingleton<IFeatureSwitches>(_switches));

    [Fact]
    public async Task Every_feature_must_be_on()
    {
        await using var app = Create();
        _switches.On.Add("beta");
        var failure = (await app.Send(new Search("x"), Token)).Failure!;
        Assert.Equal((FailureKind.Unavailable, "feature.off"), (failure.Kind, failure.Code));
        Assert.Equal(0, app.Script.Calls);

        _switches.On.Add("search"); // at once, without a restart
        Assert.Equal(1, (await app.Send(new Search("x"), Token)).Value);
    }

    [Fact]
    public async Task A_request_without_features_asks_nobody()
    {
        await using var app = Create();
        Assert.Equal(1, (await app.Send(new GetPrice("x"), Token)).Value);
        Assert.Empty(_switches.Asked);
    }

    [Fact]
    public async Task The_token_is_passed_on()
    {
        await using var app = Create();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Send(new Search("x"), new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task A_stream_is_checked_before_its_first_item()
    {
        await using var app = Create();
        await using var scope = app.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var error = await Assert.ThrowsAsync<RequestFailedException>(async () => await sender.Stream(new Export(2), Token).CountAsync(Token));
        Assert.Equal("feature.off", error.Failure.Code);
        Assert.Equal(0, app.Script.Calls);
        _switches.On.Add("export");
        Assert.Equal(2, await sender.Stream(new Export(2), Token).CountAsync(Token));
    }
}
