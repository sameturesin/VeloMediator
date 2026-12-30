using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VeloMediator.Behaviors.Tests;

public sealed class CachingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static App Create(Action<IServiceCollection>? services = null) => new(static m => m.AddBehavior(typeof(CachingBehavior<,>)), services);

    [Fact]
    public async Task The_second_query_does_not_run_the_handler()
    {
        await using var app = Create();
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Equal(2, (await app.Send(new GetPrice("b"), Token)).Value);
    }

    [Fact]
    public async Task Users_and_groups_do_not_see_each_others_responses()
    {
        await using var app = Create();
        Assert.Equal(1, (await app.Send(new GetMine("a"), Token)).Value);
        Assert.Equal(2, await app.Send(new GetOurs("a"), Token));
        app.User.UserId = "bob";
        Assert.Equal(3, (await app.Send(new GetMine("a"), Token)).Value);
        Assert.Equal(2, await app.Send(new GetOurs("a"), Token)); // the same group
        app.User.GroupId = "physics";
        Assert.Equal(4, await app.Send(new GetOurs("a"), Token));
        app.User.UserId = "ada";
        Assert.Equal(1, (await app.Send(new GetMine("a"), Token)).Value);
    }

    [Fact]
    public async Task A_user_name_cannot_be_made_to_look_like_a_key()
    {
        await using var app = Create();
        app.User.UserId = "a";
        Assert.Equal(1, (await app.Send(new GetMine("b|c"), Token)).Value);
        app.User.UserId = "a|b";
        Assert.Equal(2, (await app.Send(new GetMine("c"), Token)).Value);
    }

    [Fact]
    public async Task Nothing_is_stored_for_nobody()
    {
        await using var app = Create();
        (app.User.UserId, app.User.GroupId) = (null, null);
        Assert.Equal(1, (await app.Send(new GetMine("a"), Token)).Value);
        Assert.Equal(2, (await app.Send(new GetMine("a"), Token)).Value);
        Assert.Equal(3, await app.Send(new GetOurs("a"), Token));
        Assert.Equal(4, await app.Send(new GetOurs("a"), Token));
    }

    [Fact]
    public async Task Failures_and_exceptions_are_not_stored()
    {
        await using var app = Create();
        app.Script.Run = static (call, _) => call switch
        {
            1 => new(new Failure(FailureKind.NotFound, "none", "None.")),
            2 => throw new InvalidOperationException(),
            _ => new(call),
        };
        Assert.Equal("none", (await app.Send(new GetPrice("a"), Token)).Failure!.Code);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new GetPrice("a"), Token));
        Assert.Equal(3, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Equal(3, (await app.Send(new GetPrice("a"), Token)).Value);
    }

    [Fact]
    public async Task A_successful_command_makes_responses_invalid()
    {
        await using var app = Create();
        await app.Send(new GetPrice("a"), Token);
        app.Script.Run = static (call, _) => call == 2 ? new(new Failure(FailureKind.Conflict, "no", "No.")) : new(call);
        await app.Send(new Pay("a"), Token);
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value); // the command failed
        await app.Send(new Pay("a"), Token);
        Assert.Equal(4, (await app.Send(new GetPrice("a"), Token)).Value);
    }

    [Fact]
    public async Task A_command_succeeds_even_if_the_cache_cannot_be_told()
    {
        await using var app = Create(static s => s.AddSingleton<HybridCache, BrokenCache>());
        Assert.Equal(1, (await app.Send(new Pay("a"), Token)).Value);
        var (level, text, exception) = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.StartsWith("Pay succeeded, but the cache could not be told.", text, StringComparison.Ordinal);
        Assert.IsType<IOException>(exception);
    }

    [Fact]
    public async Task A_query_with_tags_makes_nothing_invalid()
    {
        await using var app = Create();
        await app.Send(new GetPrice("a"), Token);
        await app.Send(new Uncached("a"), Token);
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
    }

    [Fact]
    public async Task Callers_at_the_same_time_share_one_run()
    {
        await using var app = Create();
        var gate = new TaskCompletionSource();
        app.Script.Run = async (call, _) =>
        {
            await gate.Task;
            return new Failure(FailureKind.NotFound, $"run {call}", "None."); // even an answer that is not stored is shared
        };
        var both = new[] { app.Send(new GetPrice("a"), Token), app.Send(new GetPrice("a"), Token) };
        gate.SetResult();
        Assert.All(await Task.WhenAll(both), static r => Assert.Equal("run 1", r.Failure!.Code));
    }

    [Fact]
    public async Task A_caller_that_leaves_does_not_take_the_others_with_it()
    {
        await using var app = Create();
        using var source = new CancellationTokenSource();
        var ended = false;
        app.Script.Run = async (call, ct) =>
        {
            if (call == 1)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                finally
                {
                    await Task.Delay(20, CancellationToken.None);
                    ended = true;
                }
            }

            return call;
        };
        var first = app.Send(new GetPrice("a"), source.Token);
        var second = app.Send(new GetPrice("a"), Token);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.True(ended); // its scope was not disposed under the running handler
        Assert.Equal(2, (await second).Value);
    }

    [Fact]
    public async Task A_caller_that_only_waits_can_leave_at_once()
    {
        await using var app = Create();
        using var source = new CancellationTokenSource();
        var gate = new TaskCompletionSource();
        app.Script.Run = async (call, _) =>
        {
            await gate.Task;
            return call;
        };
        var first = app.Send(new GetPrice("a"), Token);
        var second = app.Send(new GetPrice("a"), source.Token);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(10), Token));
        gate.SetResult();
        Assert.Equal(1, (await first).Value);
    }

    [Fact]
    public async Task A_handler_that_cancels_itself_is_not_tried_for_ever()
    {
        await using var app = Create();
        app.Script.Run = static (_, _) => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => app.Send(new GetPrice("a"), Token));
        Assert.Equal(1, app.Script.Calls);
    }

    [Fact]
    public async Task A_distributed_cache_gets_the_response_as_json()
    {
        var shared = new DistributedCache();
        await using var first = Create(s => s.AddSingleton<IDistributedCache>(shared));
        await using var second = Create(s => s.AddSingleton<IDistributedCache>(shared));
        Assert.Equal(1, await first.Send(new GetOurs("a"), Token));
        await shared.Written.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        second.Script.Run = static (_, _) => throw new InvalidOperationException("not from the cache");
        Assert.Equal(1, await second.Send(new GetOurs("a"), Token));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Other_servers_notice_that_a_response_is_invalid(bool byHand)
    {
        var shared = new DistributedCache();
        await using var first = Create(s => s.AddSingleton<IDistributedCache>(shared));
        await using var second = Create(s => s.AddSingleton<IDistributedCache>(shared));
        first.Script.Run = second.Script.Run = static (_, _) => new(1);
        Assert.Equal(1, await first.Send(new GetTagged("a"), Token));
        Assert.Equal(1, await second.Send(new GetTagged("a"), Token)); // from now on, HybridCache alone would never look for the tag again
        await Task.Delay(100, Token);
        if (byHand)
        {
            await first.Services.GetRequiredService<HybridCache>().InvalidateTagsAsync(["prices"], Token);
        }
        else
        {
            await first.Send(new Pay("a"), Token);
        }

        second.Script.Run = static (_, _) => new(2);
        await Task.Delay(5500, Token);
        Assert.Equal(2, await second.Send(new GetTagged("a"), Token)); // although it may stay in this memory for 30 seconds
        Assert.Equal(2, await first.Send(new GetTagged("a"), Token));
    }

    [Fact]
    public async Task Servers_share_a_response_with_tags()
    {
        var shared = new DistributedCache();
        await using var first = Create(s => s.AddSingleton<IDistributedCache>(shared));
        await using var second = Create(s => s.AddSingleton<IDistributedCache>(shared));
        Assert.Equal(1, await first.Send(new GetTagged("a"), Token));
        await Task.Delay(200, Token);
        second.Script.Run = static (_, _) => throw new InvalidOperationException("not from the cache");
        Assert.Equal(1, await second.Send(new GetTagged("a"), Token));
    }

    [Fact]
    public async Task One_server_keeps_a_response_longer_than_the_stamps()
    {
        await using var app = Create(static s => s.AddDistributedMemoryCache());
        Assert.Equal(1, await app.Send(new GetTagged("a"), Token));
        await Task.Delay(5500, Token);
        Assert.Equal(1, await app.Send(new GetTagged("a"), Token));
    }

    [Fact]
    public async Task In_a_transaction_the_cache_waits_for_the_commit()
    {
        var transaction = new Transaction();
        await using var app = Create(s => s.AddSingleton<ICurrentTransaction>(transaction));
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        transaction.IsOpen = true;
        Assert.Equal(2, (await app.Send(new GetPrice("a"), Token)).Value); // it could contain changes that are taken back
        await app.Send(new Pay("a"), Token);
        transaction.IsOpen = false;
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        await Assert.Single(transaction.Actions)();
        Assert.Equal(4, (await app.Send(new GetPrice("a"), Token)).Value);
    }

    private sealed class Transaction : ICurrentTransaction
    {
        public bool IsOpen { get; set; }

        public List<Func<Task>> Actions { get; } = [];

        public void AfterCommit(Func<Task> action) => Actions.Add(action);
    }

    [Fact]
    public async Task A_response_that_json_cannot_read_never_becomes_a_wrong_response()
    {
        var shared = new DistributedCache();
        await using var first = Create(s => s.AddSingleton<IDistributedCache>(shared));
        await using var second = Create(s => s.AddSingleton<IDistributedCache>(shared));
        first.Script.Run = static (_, _) => new(7);
        Assert.Equal(7, (await first.Send(new GetPrice("a"), Token)).Value);
        await shared.Written.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await Assert.ThrowsAsync<NotSupportedException>(() => second.Send(new GetPrice("a"), Token));
    }

    [Fact]
    public async Task A_missing_user_service_is_explained()
    {
        await using var app = Create(static s => s.Remove(s.Single(static d => d.ServiceType == typeof(IRequestUser))));
        Assert.Equal(1, (await app.Send(new GetPrice("a"), Token)).Value);
        Assert.Contains("IRequestUser", (await Assert.ThrowsAsync<InvalidOperationException>(() => app.Send(new GetMine("a"), Token))).Message, StringComparison.Ordinal);
    }

    private sealed class BrokenCache : HybridCache
    {
        public override ValueTask<T> GetOrCreateAsync<TState, T>(
            string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
            => throw new IOException();

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => throw new IOException();

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => throw new IOException();

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => throw new IOException();
    }

    // HybridCache does not use the plain MemoryDistributedCache, because it would only be a second memory.
    private sealed class DistributedCache() : MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), IDistributedCache
    {
        public TaskCompletionSource Written { get; } = new();

        async Task IDistributedCache.SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token)
        {
            await SetAsync(key, value, options, token);
            Written.TrySetResult();
        }
    }
}
