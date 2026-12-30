using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;

namespace VeloMediator.AddOns;

public sealed class Payment
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required string Customer { get; init; }

    public decimal Amount { get; init; }
}

/// <summary>What an outbox table by hand would hold.</summary>
public sealed class PendingMail
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public required string Payload { get; init; }
}

public sealed class PaymentsDb(DbContextOptions<PaymentsDb> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PendingMail> Mails => Set<PendingMail>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddMediatorTables();
        modelBuilder.AddAuditTable();
        modelBuilder.Entity<Payment>().Property(static p => p.Amount).HasPrecision(18, 2);
    }
}

public sealed record Pay(string Customer, decimal Amount) : ICommand<int>;

public sealed record PayWithReceipt(string Customer, decimal Amount) : ICommand<int>;

public sealed record PayOnce(string IdempotencyKey, string Customer, decimal Amount) : ICommand<int>, IIdempotent;

[MessageName("addons.receipt-due.v1")]
public sealed record ReceiptDue(Guid Id, string Customer) : IOutboxMessage;

internal sealed class PaymentHandlers(PaymentsDb db) : IRequestHandler<Pay, int>, IRequestHandler<PayWithReceipt, int>, IRequestHandler<PayOnce, int>
{
    public ValueTask<int> Handle(Pay request, CancellationToken cancellationToken) => Add(request.Customer, request.Amount);

    public ValueTask<int> Handle(PayOnce request, CancellationToken cancellationToken) => Add(request.Customer, request.Amount);

    public ValueTask<int> Handle(PayWithReceipt request, CancellationToken cancellationToken)
    {
        db.AddToOutbox(new ReceiptDue(Guid.CreateVersion7(), request.Customer));
        return Add(request.Customer, request.Amount);
    }

    private ValueTask<int> Add(string customer, decimal amount)
    {
        db.Payments.Add(new Payment { Customer = customer, Amount = amount });
        return new(1);
    }
}

/// <summary>Notes when each message arrived.</summary>
internal sealed class Arrivals
{
    public ConcurrentDictionary<Guid, long> Times { get; } = new();
}

internal sealed class ReceiptHandler(Arrivals arrivals) : INotificationHandler<ReceiptDue>
{
    public ValueTask Handle(ReceiptDue notification, CancellationToken cancellationToken)
    {
        arrivals.Times.TryAdd(notification.Id, Stopwatch.GetTimestamp());
        return default;
    }
}

/// <summary>Small commands against a real database server, and how fast the outbox delivers.</summary>
internal static class DatabaseCosts
{
    private const int Messages = 2000;
    private const int Rounds = 300;

    public static async Task Run(string server, string connection)
    {
        connection += $";Database=addons_{Guid.NewGuid():N}";
        await using (var provider = Build(server, connection, static o => o.RunWorker = false))
        {
            await InScope(provider, static s => s.GetRequiredService<PaymentsDb>().Database.EnsureCreatedAsync());
            await CompareCommands(server, provider);
        }

        foreach (var parallelism in new[] { 4, 16 })
        {
            await MeasureOutbox(server, connection, parallelism);
        }

        await using var last = Build(server, connection, static o => o.RunWorker = false);
        await InScope(last, static s => s.GetRequiredService<PaymentsDb>().Database.EnsureDeletedAsync());
    }

    private static Task CompareCommands(string server, ServiceProvider provider)
    {
        var key = 0;
        return Turns.Compare($"{server}: one new row", 1, Rounds,
            ("By hand: SaveChanges only", () => InScope(provider, static s =>
            {
                var db = s.GetRequiredService<PaymentsDb>();
                db.Payments.Add(new Payment { Customer = "Ada", Amount = 20 });
                return db.SaveChangesAsync();
            })),
            ("By hand: transaction", () => InScope(provider, static s => InTransaction(s.GetRequiredService<PaymentsDb>(), withMail: false))),
            ("TransactionBehavior", () => InScope(provider, static s => s.GetRequiredService<ISender>().Send(new Pay("Ada", 20)).AsTask())),
            ("By hand: transaction and a row for a message", () => InScope(provider, static s => InTransaction(s.GetRequiredService<PaymentsDb>(), withMail: true))),
            ("TransactionBehavior and outbox message", () => InScope(provider, static s => s.GetRequiredService<ISender>().Send(new PayWithReceipt("Ada", 20)).AsTask())),
            ("TransactionBehavior and IdempotencyBehavior", () => InScope(provider, s => s.GetRequiredService<ISender>().Send(new PayOnce($"key-{Interlocked.Increment(ref key)}", "Ada", 20)).AsTask())));
    }

    private static Task InTransaction(PaymentsDb db, bool withMail) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Payments.Add(new Payment { Customer = "Ada", Amount = 20 });
        if (withMail)
        {
            db.Mails.Add(new PendingMail { Payload = System.Text.Json.JsonSerializer.Serialize(new ReceiptDue(Guid.CreateVersion7(), "Ada")) });
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    });

    private static async Task MeasureOutbox(string server, string connection, int parallelism)
    {
        await using var provider = Build(server, connection, o => o.Parallelism = parallelism);
        await InScope(provider, static s => s.GetRequiredService<PaymentsDb>().Set<OutboxEntry>().ExecuteDeleteAsync());
        await InScope(provider, static s =>
        {
            var db = s.GetRequiredService<PaymentsDb>();
            for (var i = 0; i < Messages; i++)
            {
                db.AddToOutbox(new ReceiptDue(Guid.CreateVersion7(), "Ada"));
            }

            return db.SaveChangesAsync();
        });

        // A full outbox: how many messages does one worker deliver in a second?
        var arrivals = provider.GetRequiredService<Arrivals>().Times;
        var workers = provider.GetServices<IHostedService>().ToArray();
        var start = Stopwatch.GetTimestamp();
        foreach (var worker in workers)
        {
            await worker.StartAsync(default);
        }

        await Until(() => arrivals.Count >= Messages);
        var perSecond = Messages / Stopwatch.GetElapsedTime(start, arrivals.Values.Max()).TotalSeconds;
        Turns.Print($"{server}: full outbox, messages per second", $"Parallelism {parallelism}", perSecond, 0);

        if (parallelism == 4)
        {
            // An idle worker: how long after the commit does the handler run?
            var delays = new double[200];
            for (var i = 0; i < delays.Length; i++)
            {
                await Task.Delay(10);
                var id = Guid.CreateVersion7();
                var saved = 0L;
                await InScope(provider, async s =>
                {
                    var db = s.GetRequiredService<PaymentsDb>();
                    db.AddToOutbox(new ReceiptDue(id, "Ada"));
                    await db.SaveChangesAsync();
                    saved = Stopwatch.GetTimestamp();
                });
                await Until(() => arrivals.ContainsKey(id));
                delays[i] = Stopwatch.GetElapsedTime(saved, arrivals[id]).TotalNanoseconds;
            }

            Array.Sort(delays);
            Turns.Print($"{server}: from the commit to the handler", "Median", delays[delays.Length / 2], 0);
            Turns.Print($"{server}: from the commit to the handler", "95th percentile", delays[delays.Length * 95 / 100], 0);
        }

        foreach (var worker in workers)
        {
            await worker.StopAsync(default);
        }
    }

    internal static async Task Until(Func<bool> condition)
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromMinutes(2))
            {
                throw new TimeoutException("The messages did not arrive.");
            }

            await Task.Delay(1);
        }
    }

    internal static async Task InScope(ServiceProvider provider, Func<IServiceProvider, Task> work)
    {
        await using var scope = provider.CreateAsyncScope();
        await work(scope.ServiceProvider);
    }

    internal static ServiceProvider Build(string server, string connection, Action<MediatorDatabaseOptions> configure, Action<MediatorBuilder>? outside = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(static l => l.ClearProviders());
        services.AddSingleton<Arrivals>();
        services.AddScoped<IRequestUser, OneUser>();
        services.AddDbContext<PaymentsDb>(o =>
        {
            _ = server == "sqlserver"
                ? o.UseSqlServer(connection, static s => s.EnableRetryOnFailure())
                : o.UseNpgsql(connection, static n => n.EnableRetryOnFailure());
        });
        services.AddMediatorDatabase<PaymentsDb>(configure);
        services.AddAuditWriter<PaymentsDb>();
        services.AddMediator(m =>
        {
            m.AddModule<AddOnsModule>();
            outside?.Invoke(m);
            m.AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(IdempotencyBehavior<,>));
        });
        return services.BuildServiceProvider();
    }
}
