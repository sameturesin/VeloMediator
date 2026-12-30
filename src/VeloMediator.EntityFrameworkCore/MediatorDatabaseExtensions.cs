using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using VeloMediator.EntityFrameworkCore.Internal;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>Connects the mediator with EF Core.</summary>
public static class MediatorDatabaseExtensions
{
    /// <summary>
    /// Prepares a <c>DbContext</c> for <see cref="TransactionBehavior{TRequest,TResponse}"/>, domain events, the outbox and
    /// <see cref="IdempotencyBehavior{TRequest,TResponse}"/>. Call it once for each context, in addition to <c>AddDbContext</c>.
    /// </summary>
    /// <typeparam name="TContext">The context. For the outbox and idempotency its model needs <see cref="AddMediatorTables"/>.</typeparam>
    /// <param name="services">The services.</param>
    /// <param name="configure">Changes the settings.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddMediatorDatabase<TContext>(this IServiceCollection services, Action<MediatorDatabaseOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(static d => d.ServiceType == typeof(Database<TContext>)))
        {
            throw new InvalidOperationException($"AddMediatorDatabase<{typeof(TContext).Name}> was already called.");
        }

        var options = new MediatorDatabaseOptions();
        configure?.Invoke(options);
        options.Validate();
        services.AddSingleton(p => new Database<TContext>(options, p));
        services.AddSingleton<Database>(static p => p.GetRequiredService<Database<TContext>>());
        services.TryAddSingleton<DatabaseCatalog>();
        services.TryAddSingleton<MessageTypes>();
        services.TryAddScoped<CurrentTransaction>();
        services.TryAddScoped<ICurrentTransaction>(static p => p.GetRequiredService<CurrentTransaction>());
        services.ConfigureDbContext<TContext>(static (p, o) => o.AddInterceptors(p.GetRequiredService<Database<TContext>>().Interceptor));
        if (options.RunWorker)
        {
            services.AddSingleton<IHostedService>(static p => ActivatorUtilities.CreateInstance<OutboxWorker>(p, p.GetRequiredService<Database<TContext>>()));
        }

        return services;
    }

    /// <summary>Adds the tables for the outbox, the inbox and idempotent commands. Call it in <c>OnModelCreating</c> and add a migration.</summary>
    /// <param name="model">The model.</param>
    /// <param name="schema">The schema of the tables, or null for the default one.</param>
    /// <returns>The same model.</returns>
    public static ModelBuilder AddMediatorTables(this ModelBuilder model, string? schema = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Ignore<INotification>(); // otherwise EF Core takes IHasDomainEvents.DomainEvents for a relationship
        model.Entity<OutboxEntry>(e =>
        {
            e.ToTable("OutboxMessages", schema);
            e.HasKey(static x => x.Id);
            e.Property(static x => x.Id).ValueGeneratedNever();
            e.Property(static x => x.Name).HasMaxLength(200);
            e.Property(static x => x.TraceParent).HasMaxLength(55).IsUnicode(false);
            e.Property(static x => x.LastError).HasMaxLength(400);
            e.HasIndex(static x => x.DueAt);
            e.HasIndex(static x => x.DeliveredAt);
            e.Property(static x => x.OrderingKey).HasMaxLength(OutboxEntry.MaxKeyLength);
            e.HasIndex(static x => new { x.OrderingKey, x.DeliveredAt, x.Position }); // finds what was not delivered before a message
            e.Ignore(static x => x.Message);
        });
        model.HasSequence<long>(Dialect.PositionSequence, schema);
        model.Entity<InboxEntry>(e =>
        {
            e.ToTable("InboxMessages", schema);
            e.HasKey(static x => new { x.MessageId, x.Handler });
            e.Property(static x => x.Handler).HasMaxLength(InboxHandler.MaxLength);
            e.HasIndex(static x => x.HandledAt);
        });
        model.Entity<IdempotencyEntry>(e =>
        {
            e.ToTable("IdempotentCommands", schema);
            e.HasKey(static x => x.Id);
            e.Property(static x => x.Id).HasMaxLength(32).ValueGeneratedNever();
            e.Property(static x => x.ContentHash).HasMaxLength(32);
            e.Property(static x => x.Command).HasMaxLength(400);
            e.HasIndex(static x => x.CreatedAt);
        });
        return model;
    }

    /// <summary>
    /// Stores a message with the next <c>SaveChanges</c> of this context. It is delivered after the commit. An entity can do the same
    /// with <see cref="IHasDomainEvents"/>.
    /// </summary>
    /// <param name="context">The context whose data the message belongs to.</param>
    /// <param name="message">The message.</param>
    /// <returns>The identifier, for <see cref="CancelOutboxMessageAsync"/> or to find the message in the table.</returns>
    public static Guid AddToOutbox(this DbContext context, IOutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(message);
        return SaveInterceptor.Of(context).Store(context, message, null);
    }

    /// <summary>
    /// Stores a message with the next <c>SaveChanges</c> of this context, like <see cref="AddToOutbox(DbContext, IOutboxMessage)"/>, but
    /// delivers it later: a reminder, or the end of a reservation.
    /// </summary>
    /// <param name="context">The context whose data the message belongs to.</param>
    /// <param name="message">The message.</param>
    /// <param name="deliverAt">
    /// The earliest time of the delivery, by the clock of the database. The message follows at the next poll of a worker. A time in the past
    /// means as soon as possible.
    /// </param>
    /// <returns>The identifier, for <see cref="CancelOutboxMessageAsync"/>.</returns>
    /// <exception cref="ArgumentException">The message is an <see cref="IOrderedMessage"/>. All later ones would have to wait for it.</exception>
    public static Guid AddToOutbox(this DbContext context, IOutboxMessage message, DateTimeOffset deliverAt)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(message);
        if (message is IOrderedMessage)
        {
            throw new ArgumentException($"'{message.GetType()}' is an IOrderedMessage, so it cannot be scheduled: all later messages with its key would have to wait for it.", nameof(message));
        }

        return SaveInterceptor.Of(context).Store(context, message, deliverAt);
    }

    /// <summary>
    /// Deletes a saved message that is not needed any more. Inside a transaction, the message is back if that is not committed.
    /// </summary>
    /// <param name="context">The context with the outbox.</param>
    /// <param name="messageId">The identifier of the message.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>
    /// False when there is no such message, when it was delivered, or when a delivery is running. A message that was given up can be deleted
    /// too.
    /// </returns>
    public static async Task<bool> CancelOutboxMessageAsync(this DbContext context, Guid messageId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await context.Set<OutboxEntry>().Where(e => e.Id == messageId && e.DeliveredAt == null && e.LeaseId == null).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Delivers a message again that was given up. Handlers that had succeeded do not run again.</summary>
    /// <param name="context">The context with the outbox.</param>
    /// <param name="messageId">The identifier of the message.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>False when there is no such message, or when it was not given up.</returns>
    public static async Task<bool> RetryOutboxMessageAsync(this DbContext context, Guid messageId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await Revive(context.Set<OutboxEntry>().Where(e => e.Id == messageId && e.GivenUpAt != null), cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Delivers all messages again that were given up. Handlers that had succeeded do not run again.</summary>
    /// <param name="context">The context with the outbox.</param>
    /// <param name="name">Only messages with this <see cref="MessageNameAttribute"/> name, or null for all.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>How many messages there were.</returns>
    public static async Task<int> RetryAllOutboxMessagesAsync(this DbContext context, string? name = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await Revive(context.Set<OutboxEntry>().Where(e => e.GivenUpAt != null && (name == null || e.Name == name)), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Counts the messages of an outbox that are not delivered, for a health check or a page for operators.</summary>
    /// <param name="context">The context with the outbox.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>The numbers at this moment.</returns>
    public static Task<OutboxStatus> GetOutboxStatusAsync(this DbContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return OutboxStatus.Read(context, cancellationToken);
    }

    /// <summary>
    /// Delivers the due messages of all registered contexts now, one after the other, and returns when there are none left. Messages that
    /// the handlers create are included, and deliveries of a running worker are waited for. For tests, and for programs without a worker
    /// that are started from time to time.
    /// </summary>
    /// <param name="services">The root provider, for example that of a <c>WebApplicationFactory</c>.</param>
    /// <param name="until">
    /// Also delivers messages that are already scheduled up to this time, so that a test does not have to wait. What the handlers schedule
    /// during the call waits for the next one. Null means only what is due.
    /// </param>
    /// <param name="cancellationToken">Stops the work. A message that is being delivered is returned.</param>
    /// <returns>How many messages this call has delivered.</returns>
    /// <exception cref="AggregateException">
    /// Handlers have failed; it contains their exceptions. The other messages were delivered, and the failed ones are repeated later as usual.
    /// </exception>
    public static Task<int> DeliverOutboxAsync(this IServiceProvider services, DateTimeOffset? until = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        return OutboxWorker.DeliverAll(services, until, cancellationToken);
    }

    private static Task<int> Revive(IQueryable<OutboxEntry> messages, CancellationToken cancellationToken) => messages.ExecuteUpdateAsync(
        static s => s.SetProperty(static e => e.GivenUpAt, (DateTimeOffset?)null).SetProperty(static e => e.Attempts, 0).SetProperty(static e => e.DueAt, static e => DateTimeOffset.UtcNow),
        cancellationToken);
}
