using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Behaviors;

namespace VeloMediator.EntityFrameworkCore.TestApp;

[MediatorModule]
public sealed partial class ShopModule;

public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public T? Value { get; init; }

    public Failure? Failure { get; init; }

    public static implicit operator Result<T>(T value) => new() { Value = value };

    public static implicit operator Result<T>(Failure failure) => new() { Failure = failure };

    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new() { Failure = failure };
}

public sealed class Order : IHasDomainEvents
{
    private readonly List<INotification> _events = [];

    public int Id { get; private set; }

    public required string Product { get; set; }

    public IReadOnlyCollection<INotification> DomainEvents => _events;

    public void ClearDomainEvents() => _events.Clear();

    public Order Raise(INotification e)
    {
        _events.Add(e);
        return this;
    }
}

/// <summary>A trace that a notification handler leaves in the database.</summary>
public sealed class Note
{
    public int Id { get; private set; }

    public required string Text { get; init; }
}

/// <summary>Inside the transaction.</summary>
public sealed record OrderPlaced(string Product) : IDomainEvent;

/// <summary>After the commit.</summary>
[MessageName("shop.order-confirmed.v1")]
public sealed record OrderConfirmed(string Product) : IOutboxMessage;

public interface ICounted;

/// <summary>In the order of one product.</summary>
[MessageName("shop.stock-changed.v1")]
public sealed record StockChanged(string Product, int Number) : IOrderedMessage, ICounted
{
    string IOrderedMessage.OrderingKey => Product;
}

[MessageName("shop.unheard.v1")]
public sealed record Unheard(string Text) : IOutboxMessage;

public sealed record Undecided : INotification;

public sealed record Work(string Name) : ICommand<Result<int>>;

public sealed record WorkInside(string Name) : ICommand<Result<int>>;

public sealed record Look : IQuery<int>;

public sealed record WorkOnce(string IdempotencyKey, string Name) : ICommand<Result<int>>, IIdempotent;

public sealed record WorkOnceBadly(string IdempotencyKey) : ICommand<Unreadable>, IIdempotent;

/// <summary>JSON can write it, but not read it.</summary>
public sealed class Unreadable
{
    private Unreadable(int secret) => Secret = secret;

    public int Secret { get; }

    public static Unreadable Create() => new(1);
}

/// <summary>What the handlers do. It belongs to one application, and each test sets it.</summary>
public sealed class Script
{
    private int _calls;

    public int Calls => _calls;

    public Func<int, ShopContext, IServiceProvider, CancellationToken, Task<Result<int>>> Work { get; set; } = static (_, db, _, _) =>
    {
        db.Orders.Add(new Order { Product = "pen" });
        return Task.FromResult<Result<int>>(1);
    };

    public Func<ShopContext, CancellationToken, Task<Result<int>>> Inside { get; set; } = static (_, _) => Task.FromResult<Result<int>>(1);

    public Func<OrderPlaced, ShopContext, CancellationToken, Task> Placed { get; set; } = static (e, db, _) =>
    {
        db.Notes.Add(new Note { Text = $"placed {e.Product}" });
        return Task.CompletedTask;
    };

    public Func<OrderConfirmed, ShopContext, CancellationToken, Task> Mail { get; set; } = static (e, db, _) =>
    {
        db.Notes.Add(new Note { Text = $"mail {e.Product}" });
        return Task.CompletedTask;
    };

    public Func<OrderConfirmed, ShopContext, CancellationToken, Task> Print { get; set; } = static (e, db, _) =>
    {
        db.Notes.Add(new Note { Text = $"print {e.Product}" });
        return Task.CompletedTask;
    };

    public Func<StockChanged, IServiceProvider, CancellationToken, Task> Stock { get; set; } = static (e, services, _) =>
    {
        services.GetRequiredService<ShopContext>().Notes.Add(new Note { Text = $"{e.Product} {e.Number}" });
        return Task.CompletedTask;
    };

    public int Count() => Interlocked.Increment(ref _calls);
}

internal sealed class WorkHandler(Script script, ShopContext db, IServiceProvider services) : IRequestHandler<Work, Result<int>>, IRequestHandler<WorkOnce, Result<int>>, IRequestHandler<WorkOnceBadly, Unreadable>, IRequestHandler<Look, int>
{
    public async ValueTask<Result<int>> Handle(Work request, CancellationToken cancellationToken) => await script.Work(script.Count(), db, services, cancellationToken);

    public async ValueTask<Result<int>> Handle(WorkOnce request, CancellationToken cancellationToken) => await script.Work(script.Count(), db, services, cancellationToken);

    public ValueTask<Unreadable> Handle(WorkOnceBadly request, CancellationToken cancellationToken) => new(Unreadable.Create());

    public ValueTask<int> Handle(Look request, CancellationToken cancellationToken) => new(db.Database.CurrentTransaction is null ? 0 : 1);
}

internal sealed class WorkInsideHandler(Script script, ShopContext db) : IRequestHandler<WorkInside, Result<int>>
{
    public async ValueTask<Result<int>> Handle(WorkInside request, CancellationToken cancellationToken) => await script.Inside(db, cancellationToken);
}

internal sealed class PlacedHandler(Script script, ShopContext db) : INotificationHandler<OrderPlaced>
{
    public async ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken) => await script.Placed(notification, db, cancellationToken);
}

internal sealed class MailHandler(Script script, ShopContext db) : INotificationHandler<OrderConfirmed>
{
    public async ValueTask Handle(OrderConfirmed notification, CancellationToken cancellationToken) => await script.Mail(notification, db, cancellationToken);
}

/// <summary>Generic, so that the tests see how such a handler is stored.</summary>
internal sealed class StockHandler<T>(Script script, IServiceProvider services) : INotificationHandler<T>
    where T : class, ICounted, INotification
{
    public async ValueTask Handle(T notification, CancellationToken cancellationToken) => await script.Stock((notification as StockChanged)!, services, cancellationToken);
}

internal sealed class PrintHandler(Script script, ShopContext db) : INotificationHandler<OrderConfirmed>
{
    public async ValueTask Handle(OrderConfirmed notification, CancellationToken cancellationToken) => await script.Print(notification, db, cancellationToken);
}

public sealed class CurrentUser : IRestorableRequestUser
{
    public string? UserId { get; set; } = "ada";

    public string? GroupId { get; set; }

    public void Restore(string? userId, string? groupId) => (UserId, GroupId) = (userId, groupId);
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Note> Notes => Set<Note>();

    public DbSet<OutboxEntry> Outbox => Set<OutboxEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Not the default names, so that the tests notice a statement that assumes them.
        modelBuilder.AddMediatorTables("messaging");
        modelBuilder.AddRecurringCommandTable("messaging").AddAuditTable("messaging");
        modelBuilder.Entity<RecurringCommandEntry>().Property(static e => e.PlannedFor).HasColumnName("planned for");
        modelBuilder.Entity<OutboxEntry>().Property(static e => e.DueAt).HasColumnName("due at");
        modelBuilder.Entity<IdempotencyEntry>().Property(static e => e.ContentHash).HasColumnName("content_hash");
    }
}
