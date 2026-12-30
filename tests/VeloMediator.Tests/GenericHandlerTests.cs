using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

/// <summary>One handler class for many entities.</summary>
public sealed class GenericHandlerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceProvider Create(Trace trace)
        => new ServiceCollection().AddSingleton(trace).AddMediator(static m => m.AddModule<TestModule>().AddBehavior(typeof(OnlyNamed<,>))).BuildServiceProvider(validateScopes: true);

    [Fact]
    public async Task A_generic_handler_works_for_every_type_that_fits()
    {
        await using var provider = Create(new());
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        Assert.Equal("Cat 1", (await mediator.Send(new Find<Cat>(1), Token)).Name);
        Assert.Equal("Dog 2", ((Dog)(await mediator.Send((object)new Find<Dog>(2), Token))!).Name);
        Assert.Equal(["Cat 0", "Cat 1"], await mediator.Stream(new ListAll<Cat>(2), Token).Select(static c => c.Name).ToArrayAsync(Token));
    }

    [Fact]
    public async Task A_handler_of_its_own_replaces_the_generic_one_for_a_request()
    {
        await using var provider = Create(new());
        await using var scope = provider.CreateAsyncScope();
        Assert.Equal("special 3", (await scope.ServiceProvider.GetRequiredService<ISender>().Send(new Find<Fox>(3), Token)).Name);
    }

    [Fact]
    public async Task A_notification_reaches_generic_and_other_handlers()
    {
        var log = new Trace();
        await using var provider = Create(log);
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
        await publisher.Publish(new Born<Cat>(new Cat { Name = "Tom" }), Token);
        await publisher.Publish(new Born<Dog>(new Dog { Name = "Rex" }), Token);
        Assert.Equal(["any Cat", "any Dog", "cat Tom"], log.Steps.Order());
    }

    [Fact]
    public async Task A_module_can_name_what_nobody_can_guess()
    {
        await using var provider = Create(new());
        await using var scope = provider.CreateAsyncScope();
        Assert.Equal("Cat to Dog", await scope.ServiceProvider.GetRequiredService<ISender>().Send(new Turn<Cat, Dog>(), Token));
    }

    [Fact]
    public async Task Telemetry_shows_the_type_arguments()
    {
        List<string> seen = [];
        using var listener = new ActivityListener
        {
            ShouldListenTo = static s => s.Name == "VeloMediator",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                lock (seen)
                {
                    seen.Add($"{a.DisplayName}|{a.GetTagItem("velomediator.message.type")}");
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        await using var provider = Create(new());
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(new Find<Cat>(1), Token);
        lock (seen)
        {
            Assert.Contains("Send Find<Cat>|VeloMediator.Tests.Find`1[VeloMediator.Tests.Cat]", seen);
        }
    }
}

public interface IAnimal
{
    string Name { get; set; }
}

public sealed class Cat : IAnimal
{
    public string Name { get; set; } = "";
}

public sealed class Dog : IAnimal
{
    public string Name { get; set; } = "";
}

public sealed class Fox : IAnimal
{
    public string Name { get; set; } = "";
}

public abstract class Ghost : IAnimal
{
    public string Name { get; set; } = "";
}

public interface INumbered
{
    int Id { get; }
}

public sealed record Find<T>(int Id) : IQuery<T>, INumbered;

public sealed record ListAll<T>(int Count) : IStreamQuery<T>;

public sealed record Born<T>(T Animal) : INotification;

public sealed record Turn<TFrom, TTo> : ICommand<string>;

internal sealed class FindHandler<T> : IRequestHandler<Find<T>, T>
    where T : IAnimal, new()
{
    public ValueTask<T> Handle(Find<T> request, CancellationToken cancellationToken) => new(new T { Name = $"{typeof(T).Name} {request.Id}" });
}

internal sealed class FindFoxHandler : IRequestHandler<Find<Fox>, Fox>
{
    public ValueTask<Fox> Handle(Find<Fox> request, CancellationToken cancellationToken) => new(new Fox { Name = $"special {request.Id}" });
}

internal sealed class ListHandler<T> : IStreamQueryHandler<ListAll<T>, T>
    where T : IAnimal, new()
{
    public async IAsyncEnumerable<T> Handle(ListAll<T> query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 0; i < query.Count; i++)
        {
            await Task.Yield();
            yield return new T { Name = $"{typeof(T).Name} {i}" };
        }
    }
}

internal sealed class BornHandler<T>(Trace log) : INotificationHandler<Born<T>>
    where T : IAnimal
{
    public ValueTask Handle(Born<T> notification, CancellationToken cancellationToken)
    {
        log.Steps.Add($"any {typeof(T).Name}");
        return default;
    }
}

internal sealed class CatBornHandler(Trace log) : INotificationHandler<Born<Cat>>
{
    public ValueTask Handle(Born<Cat> notification, CancellationToken cancellationToken)
    {
        log.Steps.Add($"cat {notification.Animal.Name}");
        return default;
    }
}

internal sealed class TurnHandler<TFrom, TTo> : IRequestHandler<Turn<TFrom, TTo>, string>
{
    public ValueTask<string> Handle(Turn<TFrom, TTo> request, CancellationToken cancellationToken) => new($"{typeof(TFrom).Name} to {typeof(TTo).Name}");
}

/// <summary>A constraint of its own, so the generator decides for each closed message.</summary>
public sealed class OnlyNamed<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, INumbered
    where TResponse : IAnimal
{
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken) => next.Invoke(request, cancellationToken);
}
