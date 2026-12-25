using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Behaviors.Tests;

public sealed class ValidationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(params IValidator<Pay>[] validators) => new(static m => m.AddBehavior(typeof(ValidationBehavior<,>)), s =>
    {
        foreach (var validator in validators)
        {
            s.AddSingleton(validator);
        }

        s.AddSingleton<IValidator<Plain>>(new NameValidator<Plain>(static p => p.Name, "plain"));
    });

    [Fact]
    public async Task A_valid_request_reaches_its_handler()
    {
        await using var app = Create(new NameValidator<Pay>(static p => p.Name, "a"));
        Assert.Equal(1, (await app.Send(new Pay("x"), Token)).Value);
    }

    [Fact]
    public async Task A_request_without_a_validator_is_valid()
    {
        await using var app = Create();
        Assert.Equal(1, (await app.Send(new Pay(""), Token)).Value);
    }

    [Fact]
    public async Task All_problems_of_all_validators_are_reported()
    {
        await using var app = Create(new NameValidator<Pay>(static p => p.Name, "a"), new NameValidator<Pay>(static p => p.Name, "b"));
        var failure = (await app.Send(new Pay(""), Token)).Failure!;
        Assert.Equal((FailureKind.Validation, "validation"), (failure.Kind, failure.Code));
        Assert.Equal(["a", "b"], failure.Details!.Select(static d => d.Code));
        Assert.All(failure.Details!, static d => Assert.Equal("Name", d.Member));
        Assert.Equal(0, app.Script.Calls);
    }

    [Fact]
    public async Task A_response_that_cannot_hold_a_failure_becomes_an_exception()
    {
        await using var app = Create();
        var error = await Assert.ThrowsAsync<RequestFailedException>(() => app.Send(new Plain(""), Token));
        Assert.Equal("plain", Assert.Single(error.Failure.Details!).Code);
    }

    [Fact]
    public async Task Warnings_do_not_stop_a_request()
    {
        await using var app = Create(new NameValidator<Pay>(static p => p.Name, "a", Severity.Warning), new NameValidator<Pay>(static p => p.Name, "b", Severity.Info));
        Assert.Null((await app.Send(new Pay(""), Token)).Failure);
    }

    [Fact]
    public async Task Validators_never_run_at_the_same_time()
    {
        var running = 0;
        await using var app = Create(new Slow(Run), new Slow(Run));
        Assert.Null((await app.Send(new Pay("x"), Token)).Failure);

        async Task Run()
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            await Task.Delay(20, Token);
            Interlocked.Decrement(ref running);
        }
    }

    [Fact]
    public async Task A_finding_about_the_whole_request_has_no_member()
    {
        await using var app = Create(new Whole());
        var detail = Assert.Single((await app.Send(new Pay("x"), Token)).Failure!.Details!);
        Assert.Equal((null, "validation", "Not today."), (detail.Member, detail.Code, detail.Message));
    }

    private sealed class Slow : AbstractValidator<Pay>
    {
        public Slow(Func<Task> run) => RuleFor(static p => p.Name).MustAsync(async (_, _) =>
        {
            await run();
            return true;
        });
    }

    private sealed class Whole : AbstractValidator<Pay>
    {
        public override Task<ValidationResult> ValidateAsync(ValidationContext<Pay> context, CancellationToken cancellation = default)
            => Task.FromResult(new ValidationResult([new ValidationFailure("", "Not today.")]));
    }
}
