using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using VeloMediator.AI;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;

namespace VeloMediator.AddOns;

[RequireFeature("orders.export")]
public sealed record Switched(int Page) : IQuery<Result<int>>;

[Cached(CacheScope.Everyone, ExpirationSeconds = 3600, Tags = ["orders"])]
public sealed record StoredWithTag(int Page) : IQuery<Result<int>>, ICacheKey
{
    public string CacheKey => $"{Page}";
}

public sealed record Numbers(int Count) : IStreamQuery<int>;

[AITool("Finds the length of a product name."), AllowEveryone]
public sealed record Measure(string Product) : IQuery<int>;

public sealed record PayInOrder(string Customer, decimal Amount) : ICommand<int>;

[MessageName("addons.stock-changed.v1")]
public sealed record StockChanged(Guid Id, string Product) : IOutboxMessage, IOrderedMessage
{
    public string OrderingKey => Product;
}

internal sealed class FeatureHandlers : IRequestHandler<Switched, Result<int>>, IRequestHandler<StoredWithTag, Result<int>>, IRequestHandler<Measure, int>, IStreamQueryHandler<Numbers, int>
{
    public ValueTask<Result<int>> Handle(Switched request, CancellationToken cancellationToken) => new(request.Page);

    public ValueTask<Result<int>> Handle(StoredWithTag request, CancellationToken cancellationToken) => new(request.Page);

    public ValueTask<int> Handle(Measure request, CancellationToken cancellationToken) => new(request.Product.Length);

    public async IAsyncEnumerable<int> Handle(Numbers query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        for (var i = 0; i < query.Count; i++)
        {
            yield return i;
        }
    }
}

internal sealed class OrderedPaymentHandler(PaymentsDb db) : IRequestHandler<PayInOrder, int>
{
    public ValueTask<int> Handle(PayInOrder request, CancellationToken cancellationToken)
    {
        db.AddToOutbox(new StockChanged(Guid.CreateVersion7(), request.Customer));
        db.Payments.Add(new Payment { Customer = request.Customer, Amount = request.Amount });
        return new(1);
    }
}

internal sealed class StockHandler(Arrivals arrivals) : INotificationHandler<StockChanged>
{
    public ValueTask Handle(StockChanged notification, CancellationToken cancellationToken)
    {
        arrivals.Times.TryAdd(notification.Id, Stopwatch.GetTimestamp());
        return default;
    }
}

internal sealed class AllOn : IFeatureSwitches
{
    public ValueTask<bool> IsOn(string feature, CancellationToken cancellationToken) => new(true);
}

/// <summary>HybridCache ignores the plain MemoryDistributedCache, because it is no second level. This one stands for a server such as Redis, without its network.</summary>
internal sealed class SharedCache(IOptions<MemoryDistributedCacheOptions> options) : MemoryDistributedCache(options);

/// <summary>The features since 1.0.0-preview.3, without a database.</summary>
internal static class FeatureCosts
{
    private static readonly Switched s_switched = new(1);
    private static readonly StoredWithTag s_stored = new(1);
    private static readonly Numbers s_numbers = new(100);
    private static readonly Measure s_measure = new("keyboard");

    public static async Task Run()
    {
        var none = Build(static _ => { });
        var switches = Build(static m => m.AddBehavior(typeof(FeatureBehavior<,>)));
        await Compare("Feature switch", ("No behavior", () => Send(none, s_switched)), ("By hand", () => SwitchByHand(none)), ("FeatureBehavior", () => Send(switches, s_switched)));

        var one = Build(static m => m.AddBehavior(typeof(CachingBehavior<,>)));
        var shared = Build(static m => m.AddBehavior(typeof(CachingBehavior<,>)), static s => s.AddSingleton<IDistributedCache, SharedCache>());
        await Compare("Caching with a tag, response found", ("No behavior", () => Send(none, s_stored)), ("One server", () => Send(one, s_stored)), ("Several servers with a shared cache", () => Send(shared, s_stored)));

        var logging = Build(static m => m.AddBehavior(typeof(StreamLoggingBehavior<,>)));
        var timeout = Build(static m => m.AddBehavior(typeof(StreamTimeoutBehavior<,>)));
        await Compare("Stream of 100 items", ("No behavior", () => Read(none)), ("StreamLoggingBehavior", () => Read(logging)), ("StreamTimeoutBehavior", () => Read(timeout)));

        await Compare("Query as a tool of an AI model", ("Send", () => Send(none, s_measure)), ("AIFunction.InvokeAsync", () => Call(none)));
    }

    public static async Task RunDatabase(string server, string connection)
    {
        connection += $";Database=features_{Guid.NewGuid():N}";
        await using var plain = DatabaseCosts.Build(server, connection, static o => o.RunWorker = false);
        await using var audited = DatabaseCosts.Build(server, connection, static o => o.RunWorker = false, static m => m.AddBehavior(typeof(AuditBehavior<,>)));
        await DatabaseCosts.InScope(plain, static s => s.GetRequiredService<PaymentsDb>().Database.EnsureCreatedAsync());
        try
        {
            await Turns.Compare($"{server}: one new row", 1, 300,
                ("TransactionBehavior", () => Pay(plain, new Pay("Ada", 20))),
                ("The same, and a row for the audit by hand", async () =>
                {
                    await Pay(plain, new Pay("Ada", 20));
                    await DatabaseCosts.InScope(plain, static s =>
                    {
                        var db = s.GetRequiredService<PaymentsDb>();
                        db.Mails.Add(new PendingMail { Payload = "Pay" });
                        return db.SaveChangesAsync();
                    });
                }),
                ("TransactionBehavior and the audit table", () => Pay(audited, new Pay("Ada", 20))),
                ("TransactionBehavior and outbox message", () => Pay(plain, new PayWithReceipt("Ada", 20))),
                ("TransactionBehavior and ordered outbox message", () => Pay(plain, new PayInOrder("Ada", 20))));

            await Deliver(server, connection, "without a key", 2000, static _ => new ReceiptDue(Guid.CreateVersion7(), "Ada"));
            await Deliver(server, connection, "100 keys", 2000, static i => new StockChanged(Guid.CreateVersion7(), $"p{i % 100}"));
            if (server == "postgresql")
            {
                await Deliver(server, connection, "100 keys, statistics from before", 2000, static i => new StockChanged(Guid.CreateVersion7(), $"p{i % 100}"), withOldStatistics: true);
            }

            await Deliver(server, connection, "one key", 500, static _ => new StockChanged(Guid.CreateVersion7(), "p"));
        }
        finally
        {
            await DatabaseCosts.InScope(plain, static s => s.GetRequiredService<PaymentsDb>().Database.EnsureDeletedAsync());
        }
    }

    private static async Task Deliver(string server, string connection, string name, int count, Func<int, IOutboxMessage> create, bool withOldStatistics = false)
    {
        await using var provider = DatabaseCosts.Build(server, connection, static o => o.Parallelism = 16);
        if (withOldStatistics)
        {
            // PostgreSQL has last looked at the table when all messages had one key, and it does not look again.
            await Fill(static _ => new StockChanged(Guid.CreateVersion7(), "p"));
            await DatabaseCosts.InScope(provider, static s => s.GetRequiredService<PaymentsDb>().Database.ExecuteSqlRawAsync(
                "ANALYZE \"OutboxMessages\"; ALTER TABLE \"OutboxMessages\" SET (autovacuum_enabled = off)"));
        }

        await Fill(create);

        async Task Fill(Func<int, IOutboxMessage> message)
        {
            await DatabaseCosts.InScope(provider, static s => s.GetRequiredService<PaymentsDb>().Set<OutboxEntry>().ExecuteDeleteAsync());
            await DatabaseCosts.InScope(provider, s =>
            {
                var db = s.GetRequiredService<PaymentsDb>();
                for (var i = 0; i < count; i++)
                {
                    db.AddToOutbox(message(i));
                }

                return db.SaveChangesAsync();
            });
        }

        var arrivals = provider.GetRequiredService<Arrivals>().Times;
        var workers = provider.GetServices<IHostedService>().ToArray();
        var start = Stopwatch.GetTimestamp();
        foreach (var worker in workers)
        {
            await worker.StartAsync(default);
        }

        await DatabaseCosts.Until(() => arrivals.Count >= count);
        Turns.Print($"{server}: full outbox, messages per second", name, count / Stopwatch.GetElapsedTime(start, arrivals.Values.Max()).TotalSeconds, 0);
        foreach (var worker in workers)
        {
            await worker.StopAsync(default);
        }

        if (withOldStatistics)
        {
            await DatabaseCosts.InScope(provider, static s => s.GetRequiredService<PaymentsDb>().Database.ExecuteSqlRawAsync("ALTER TABLE \"OutboxMessages\" RESET (autovacuum_enabled)"));
        }
    }

    private static Task Compare(string scenario, params (string, Func<Task>)[] contenders) => Turns.Compare(scenario, 500, 300, contenders);

    private static ServiceProvider Build(Action<MediatorBuilder> configure, Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(static l => l.ClearProviders().AddProvider(new NoLog()));
        more?.Invoke(services);
        services.AddHybridCache();
        services.AddScoped<IFeatureSwitches, AllOn>();
        services.AddScoped<IRequestUser, OneUser>();
        services.AddMediator(m => configure(m.AddModule<AddOnsModule>()));
        services.AddMediatorTools();
        return services.BuildServiceProvider();
    }

    private static Task Pay(ServiceProvider provider, ICommand<int> command) => DatabaseCosts.InScope(provider, s => s.GetRequiredService<ISender>().Send(command).AsTask());

    private static async Task Send<T>(ServiceProvider provider, IRequest<T> request)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }

    private static async Task SwitchByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<IFeatureSwitches>().IsOn("orders.export", default))
        {
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(s_switched);
        }
    }

    private static async Task Read(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await foreach (var _ in scope.ServiceProvider.GetRequiredService<ISender>().Stream(s_numbers))
        {
        }
    }

    private static async Task Call(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetMediatorTools()[0].InvokeAsync(new AIFunctionArguments { ["product"] = "keyboard" });
    }
}
