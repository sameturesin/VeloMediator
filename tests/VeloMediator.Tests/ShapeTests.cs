using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public T? Value { get; init; }

    public Failure? Failure { get; init; }

    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new() { Failure = failure };
}

public readonly record struct Outcome(Failure? Failure) : IFailureResult<Outcome>, IHasFailure
{
    // Explicit on purpose: generated code must not call it as a member of the type.
    static Outcome IFailureResult<Outcome>.FromFailure(Failure failure) => new(failure);
}

public sealed record Measure(int Value) : IQuery<Result<int>>;

public sealed record Describe(string Text) : IQuery<Result<string>>;

public sealed record Close : ICommand<Outcome>;

internal sealed class ShapeHandler : IRequestHandler<Measure, Result<int>>, IRequestHandler<Describe, Result<string>>, IRequestHandler<Close, Outcome>
{
    public ValueTask<Result<int>> Handle(Measure request, CancellationToken cancellationToken) => new(new Result<int> { Value = request.Value });

    public ValueTask<Result<string>> Handle(Describe request, CancellationToken cancellationToken) => new(new Result<string> { Value = request.Text });

    public ValueTask<Outcome> Handle(Close request, CancellationToken cancellationToken) => default;
}

/// <summary>Sees the value inside the result. Its second type argument is not the response, and may be a value type.</summary>
public sealed class ValueBehavior<TRequest, TValue>(Trace trace) : IPipelineBehavior<TRequest, Result<TValue>>
    where TRequest : IRequest<Result<TValue>>
{
    public async ValueTask<Result<TValue>> Handle(TRequest request, RequestPipeline<TRequest, Result<TValue>> next, CancellationToken cancellationToken)
    {
        var result = await next.Invoke(request, cancellationToken);
        trace.Steps.Add($"value {result.Value}");
        return result;
    }
}

/// <summary>For one request.</summary>
public sealed class DescribeBehavior(Trace trace) : IPipelineBehavior<Describe, Result<string>>
{
    public ValueTask<Result<string>> Handle(Describe request, RequestPipeline<Describe, Result<string>> next, CancellationToken cancellationToken)
    {
        trace.Steps.Add("describe");
        return next.Invoke(request, cancellationToken);
    }
}

public sealed class RefuseBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public static readonly Failure Reason = new(FailureKind.Forbidden, "refused", "secret detail", [new("Id", "missing", "Id is missing")]);

    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => new(next.Fail(Reason));
}

public sealed class ShapeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ServiceLifetime.Transient)]
    [InlineData(ServiceLifetime.Scoped)]
    public async Task Behaviors_of_other_shapes_run_for_the_requests_they_match(ServiceLifetime lifetime)
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(ValueBehavior<,>), lifetime).AddBehavior(typeof(DescribeBehavior), lifetime));
        Assert.Equal("value 5", (await provider.Send(new Measure(5), Token)).Trace);
        Assert.Equal("describe > value text", (await provider.Send(new Describe("text"), Token)).Trace);
        Assert.Equal("handler", (await provider.Send(new GetName(1), Token)).Trace);
    }

    [Fact]
    public async Task Fail_creates_the_response_when_its_type_allows_it()
    {
        // A behavior in front, so that the failure passes through more than one step.
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(RefuseBehavior<,>)).AddBehavior(typeof(QueryBehavior<,>)));
        var reason = RefuseBehavior<Close, Outcome>.Reason;
        Assert.Equal(reason.Code, (await provider.Send(new Measure(1), Token)).Response.Failure?.Code);
        Assert.Equal(reason, (await provider.Send(new Close(), Token)).Response.Failure);
    }

    [Fact]
    public async Task Fail_throws_when_the_response_cannot_carry_a_failure()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(RefuseBehavior<,>)));
        var error = await Assert.ThrowsAsync<RequestFailedException>(() => provider.Send(new CountNames(), Token));
        Assert.Equal("refused", error.Failure.Code);
        Assert.Contains("refused", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fail_can_be_tested_without_a_container()
    {
        var behavior = new RefuseBehavior<Measure, Result<int>>();
        var next = RequestPipeline<Measure, Result<int>>.From(static (_, _) => throw new InvalidOperationException("must not run"), static failure => new() { Failure = failure });
        Assert.Equal("refused", (await behavior.Handle(new(1), next, Token)).Failure?.Code);
        await Assert.ThrowsAsync<RequestFailedException>(async () => await behavior.Handle(new(1), RequestPipeline<Measure, Result<int>>.From(static (_, _) => default), Token));
    }

    [Fact]
    public void A_missing_decision_fails_at_startup()
    {
        // As if the behavior had been added in a project that cannot see the requests.
        Internal.BehaviorCatalog.Add(typeof(UndecidedBehavior<,>), new Undecided());
        var error = Assert.Throws<MediatorConfigurationException>(() => new ServiceCollection().AddMediator(m =>
        {
            m.AddModule<TestModule>();
            var hidden = typeof(UndecidedBehavior<,>);
#pragma warning disable VMED008 // The run-time check is under test.
            m.AddBehavior(hidden);
#pragma warning restore VMED008
        }));
        Assert.Contains("ModuleBehavior", error.Message, StringComparison.Ordinal);
    }

    private sealed class UndecidedBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
    }

    private sealed class Undecided : Internal.ExplicitBehaviorCloser
    {
        public override bool TryClose(Type request, ServiceLifetime lifetime, out object? node)
        {
            node = null;
            return false;
        }
    }
}

public sealed class RegistrationTests
{
    private readonly MediatorBuilder _builder = Capture();

    [Fact]
    public void One_request_cannot_be_registered_twice()
    {
        _builder.AddRequest<GetName, string, GetNameHandler>(ServiceLifetime.Scoped, static () => null!);
        Assert.Contains("More than one handler", Assert.Throws<MediatorConfigurationException>(() => _builder.AddRequest<GetName, string, GetNameHandler>(ServiceLifetime.Scoped, static () => null!)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_exception_always_has_a_failure()
    {
        var cause = new InvalidOperationException();
        var withCause = new RequestFailedException("text", cause);
        Assert.Equal(("text", cause, FailureKind.Unexpected), (withCause.Message, withCause.InnerException, withCause.Failure.Kind));
        Assert.Equal(("text", FailureKind.Unexpected), (new RequestFailedException("text").Message, new RequestFailedException("text").Failure.Kind));
        var failure = new Failure(FailureKind.Conflict, "taken", "The name Ada is taken.");
        Assert.Same(failure, new RequestFailedException(failure).Failure);
        Assert.DoesNotContain("Ada", new RequestFailedException(failure).Message, StringComparison.Ordinal);
        Assert.Contains("Conflict, taken", new RequestFailedException(failure).Message, StringComparison.Ordinal);
        Assert.Contains("unexpected", new RequestFailedException().Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(static () => new RequestFailedException((Failure)null!));
    }

    private static MediatorBuilder Capture()
    {
        MediatorBuilder? result = null;
        new ServiceCollection().AddMediator(m => result = m);
        return result!;
    }
}

public sealed class CancellationTests
{
    [Fact]
    public async Task The_token_reaches_the_handler_through_every_behavior()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)).AddBehavior(typeof(QueryBehavior<,>)));
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.Send(new GetName(1), source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public async Task An_exception_of_the_handler_arrives_unchanged_and_does_not_disturb_other_sends()
    {
        await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
        await Parallel.ForAsync(0, 200, TestContext.Current.CancellationToken, async (i, ct) =>
        {
            var id = i % 2 == 0 ? i : -i;
            if (id < 0)
            {
                Assert.Equal("negative id", (await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Send(new Rename(id), ct))).Message);
            }
            else
            {
                Assert.Equal("log > handler", (await provider.Send(new Rename(id), ct)).Trace);
            }
        });
    }

    [Fact]
    public async Task The_first_sends_of_a_message_may_happen_at_the_same_time()
    {
        for (var round = 0; round < 20; round++)
        {
            await using var provider = Application.Build(m => m.AddBehavior(typeof(LogBehavior<,>)));
            using var start = new Barrier(8);
            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
            {
                start.SignalAndWait(TestContext.Current.CancellationToken);
                return provider.Send(new GetName(i), TestContext.Current.CancellationToken);
            })));
            Assert.All(results, static r => Assert.Equal("log > handler", r.Trace));
        }
    }
}
