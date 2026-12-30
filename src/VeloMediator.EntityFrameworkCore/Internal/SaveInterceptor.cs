using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Behaviors;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>What the package knows about one context object while a command or a handler uses it.</summary>
internal sealed class ContextState
{
    /// <summary>The scope of the running command. Null outside of one.</summary>
    public IServiceProvider? Services { get; set; }

    /// <summary>A command inside another command has failed, and its changes are in the same transaction.</summary>
    public bool InnerFailed { get; set; }

    public bool HasNewMessages { get; set; }

    /// <summary>New ordered messages that are not saved, in the order in which they were added.</summary>
    public List<OutboxEntry> Unplaced { get; } = [];
}

/// <summary>Publishes the events of entities when they are saved, and turns outbox messages into rows of the same save.</summary>
internal sealed class SaveInterceptor(Database database) : SaveChangesInterceptor
{
    private const int MaxRounds = 100;

    private readonly ConditionalWeakTable<DbContext, ContextState> _states = [];

    public static SaveInterceptor Of(DbContext context)
        => context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.Interceptors?.OfType<SaveInterceptor>().FirstOrDefault()
            ?? throw new InvalidOperationException($"'{context.GetType().Name}' is not prepared. Call services.AddMediatorDatabase<{context.GetType().Name}>() and get the context from the container.");

    public ContextState StateOf(DbContext context) => _states.GetOrCreateValue(context);

    /// <summary>A pooled context is used again, so nothing may stay behind.</summary>
    public void Forget(DbContext context) => _states.Remove(context);

    public Guid Store(DbContext context, IOutboxMessage message, DateTimeOffset? deliverAt)
    {
        if (context.Model.FindEntityType(typeof(OutboxEntry)) is null)
        {
            throw new InvalidOperationException($"'{context.GetType().Name}' has no outbox table. Call modelBuilder.AddMediatorTables() in OnModelCreating and add a migration.");
        }

        var entry = new OutboxEntry(message, MessageTypes.NameOf(message.GetType()), JsonSerializer.Serialize(message, message.GetType(), database.Options.Json), Activity.Current?.Id, deliverAt);
        var state = StateOf(context);
        if (UserOf(context, state) is { } user)
        {
            (entry.UserId, entry.GroupId) = (user.UserId, user.GroupId);
        }

        context.Add(entry);
        state.HasNewMessages = true;
        if (entry.OrderingKey is not null)
        {
            state.Unplaced.Add(entry);
        }

        return entry.Id;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context!;
        for (var round = 0; Take(context) is { Count: > 0 } events; round++)
        {
            if (round == MaxRounds)
            {
                throw new InvalidOperationException($"The domain events of '{context.GetType().Name}' cause new ones again and again. The last one is '{events[0].GetType()}'.");
            }

            foreach (var e in events)
            {
                if (!StoreIfOutbox(context, e))
                {
                    await Publisher(context, e).Publish((object)e, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        if (Unplaced(context) is { Count: > 0 } ordered)
        {
            var sql = Dialect.Of(context).SelectNumber(context);
            for (var i = 0; i < ordered.Count; i += Dialect.PositionsPerNumber)
            {
                Place(ordered, i, (await context.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken).ConfigureAwait(false))[0]);
            }
        }

        return result;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        var context = eventData.Context!;
        foreach (var e in Take(context))
        {
            if (!StoreIfOutbox(context, e))
            {
                throw new InvalidOperationException($"'{e.GetType()}' has handlers that are asynchronous. Use SaveChangesAsync.");
            }
        }

        if (Unplaced(context) is { Count: > 0 } ordered)
        {
            var sql = Dialect.Of(context).SelectNumber(context);
            for (var i = 0; i < ordered.Count; i += Dialect.PositionsPerNumber)
            {
                Place(ordered, i, context.Database.SqlQueryRaw<long>(sql).ToList()[0]);
            }
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Saved(eventData.Context!);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Saved(eventData.Context!);
        return new(result);
    }

    /// <summary>Call it after a commit.</summary>
    public void Committed(DbContext context)
    {
        if (_states.TryGetValue(context, out var state) && state.HasNewMessages)
        {
            state.HasNewMessages = false;
            database.WakeUp.Set();
        }
    }

    private List<OutboxEntry>? Unplaced(DbContext context) => _states.TryGetValue(context, out var state) ? state.Unplaced : null;

    private static void Place(List<OutboxEntry> ordered, int first, long number)
    {
        for (var i = first; i < Math.Min(ordered.Count, first + Dialect.PositionsPerNumber); i++)
        {
            ordered[i].Position = (number * Dialect.PositionsPerNumber) + i - first;
        }
    }

    /// <summary>The user of the scope that the context belongs to. A pooled context outside of a command belongs to none.</summary>
    private IRequestUser? UserOf(DbContext context, ContextState state)
    {
        var services = state.Services ?? context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
        return services is null || ReferenceEquals(services, database.Root) ? null : services.GetService<IRequestUser>();
    }

    private void Saved(DbContext context)
    {
        Unplaced(context)?.Clear();

        // With a transaction, nobody can see the messages yet.
        if (context.Database.CurrentTransaction is null)
        {
            Committed(context);
        }
    }

    // Reading the entries looks for changes first, so entities that are only reachable through others are found too.
    private static List<INotification> Take(DbContext context)
    {
        List<INotification> events = [];
        foreach (var entry in context.ChangeTracker.Entries<IHasDomainEvents>().ToArray())
        {
            if (entry.Entity.DomainEvents.Count > 0)
            {
                events.AddRange(entry.Entity.DomainEvents);
                entry.Entity.ClearDomainEvents();
            }
        }

        return events;
    }

    private bool StoreIfOutbox(DbContext context, INotification notification)
    {
        switch (notification)
        {
            case IOutboxMessage and IDomainEvent or not (IOutboxMessage or IDomainEvent):
                throw new InvalidOperationException($"'{notification.GetType()}' must be either an IDomainEvent (inside the transaction) or an IOutboxMessage (after the commit).");
            case IOutboxMessage message:
                Store(context, message, null);
                return true;
            default:
                return false;
        }
    }

    private IPublisher Publisher(DbContext context, INotification notification)
        => StateOf(context).Services?.GetRequiredService<IPublisher>() ?? throw new InvalidOperationException(
            $"'{notification.GetType()}' was raised outside of a command, so there is no transaction that its handlers could belong to. Save the entity in a command that runs through TransactionBehavior.");
}
