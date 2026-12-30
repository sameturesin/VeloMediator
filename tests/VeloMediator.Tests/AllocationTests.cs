using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Tests;

/// <summary>Guards the memory targets. Unlike times, allocated bytes are exact on any machine.</summary>
public sealed class AllocationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_synchronous_singleton_send_allocates_nothing(int behaviors)
    {
        using var provider = Build(behaviors, ServiceLifetime.Singleton);
        var sender = provider.GetRequiredService<ISender>();
        var request = new Plain();
        Assert.Equal(0, Measure(() => sender.Send(request)));

        IRequest<string> unknown = request;
        Assert.Equal(0, Measure(() => sender.Send(unknown)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_scoped_send_allocates_only_the_transient_behaviors(int behaviors)
    {
        using var provider = Build(behaviors, ServiceLifetime.Transient);
        using var scope = provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var request = new Plain();
        Assert.Equal(behaviors * 24, Measure(() => sender.Send(request))); // 24 bytes is the smallest object
    }

    [Fact]
    public void A_synchronous_singleton_publish_allocates_nothing()
    {
        using var provider = Build(0, ServiceLifetime.Singleton);
        var publisher = provider.GetRequiredService<IPublisher>();
        var notification = new Ping();
        Assert.Equal(0, Measure(() =>
        {
            var task = publisher.Publish(notification);
            return new(task.IsCompletedSuccessfully ? "plain" : "");
        }));
    }

    private static ServiceProvider Build(int behaviors, ServiceLifetime lifetime) => new ServiceCollection().AddMediator(m =>
    {
        m.AddModule<TestModule>();
        if (behaviors >= 3)
        {
            m.AddBehavior(typeof(PassA<,>), lifetime).AddBehavior(typeof(PassB<,>), lifetime).AddBehavior(typeof(PassC<,>), lifetime);
        }

        if (behaviors >= 6)
        {
            m.AddBehavior(typeof(PassD<,>), lifetime).AddBehavior(typeof(PassE<,>), lifetime).AddBehavior(typeof(PassF<,>), lifetime);
        }
    }).BuildServiceProvider();

    private static long Measure(Func<ValueTask<string>> send)
    {
        const int Sends = 1000;
        Run(send, Sends);
        Thread.Sleep(200); // the container compiles its resolvers in the background after a few calls
        Run(send, Sends);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(send, Sends);
        return (GC.GetAllocatedBytesForCurrentThread() - before) / Sends;

        static void Run(Func<ValueTask<string>> send, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var result = send();
                if (!result.IsCompletedSuccessfully || result.Result != "plain")
                {
                    throw new InvalidOperationException("Expected a synchronous result.");
                }
            }
        }
    }
}
