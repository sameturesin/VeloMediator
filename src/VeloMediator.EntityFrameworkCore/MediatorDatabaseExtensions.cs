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
        services.AddSingleton(_ => new Database<TContext>(options));
        services.AddSingleton<Database>(static p => p.GetRequiredService<Database<TContext>>());
        services.TryAddSingleton<DatabaseCatalog>();
        services.ConfigureDbContext<TContext>(static (p, o) => o.AddInterceptors(p.GetRequiredService<Database<TContext>>().Interceptor));
        if (options.RunWorker)
        {
            services.TryAddSingleton<MessageTypes>();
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
            e.Ignore(static x => x.Message);
        });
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
    public static void AddToOutbox(this DbContext context, IOutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(message);
        SaveInterceptor.Of(context).Store(context, message);
    }

    /// <summary>Delivers a message again that was given up. Handlers that had succeeded do not run again.</summary>
    /// <param name="context">The context with the outbox.</param>
    /// <param name="messageId">The identifier of the message.</param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>False when there is no such message, or when it was not given up.</returns>
    public static async Task<bool> RetryOutboxMessageAsync(this DbContext context, Guid messageId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await context.Set<OutboxEntry>().Where(e => e.Id == messageId && e.GivenUpAt != null).ExecuteUpdateAsync(
            static s => s.SetProperty(static e => e.GivenUpAt, (DateTimeOffset?)null).SetProperty(static e => e.Attempts, 0).SetProperty(static e => e.DueAt, static e => DateTimeOffset.UtcNow),
            cancellationToken).ConfigureAwait(false) == 1;
    }
}
