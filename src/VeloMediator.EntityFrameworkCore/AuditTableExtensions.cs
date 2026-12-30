using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VeloMediator.Behaviors;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>A ready-made table for the entries of <c>AuditBehavior</c>.</summary>
public static class AuditTableExtensions
{
    /// <summary>
    /// Registers an <see cref="IAuditWriter"/> that writes to the audit table of a context. It works with every relational provider. Add
    /// <c>AuditBehavior</c> from the package VeloMediator.Behaviors to the pipeline. A writer that is already registered stays.
    /// </summary>
    /// <remarks>
    /// Each entry is saved on its own, with a new context, after the command has ended. So refused and failed commands are recorded too. A
    /// process that dies between the commit of a command and this moment leaves no entry.
    /// </remarks>
    /// <typeparam name="TContext">The context. Its model needs <see cref="AddAuditTable"/>.</typeparam>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddAuditWriter<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IAuditWriter, Writer<TContext>>();
        return services;
    }

    /// <summary>
    /// Adds the audit table. Call it in <c>OnModelCreating</c> and add a migration. Read it with <c>context.Set&lt;AuditTableEntry&gt;()</c>.
    /// Nothing is deleted unless <see cref="MediatorDatabaseOptions.KeepAudit"/> says so.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="schema">The schema of the table, or null for the default one.</param>
    /// <returns>The same model.</returns>
    public static ModelBuilder AddAuditTable(this ModelBuilder model, string? schema = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Entity<AuditTableEntry>(e =>
        {
            e.ToTable("AuditEntries", schema);
            e.HasKey(static x => x.Id);
            e.Property(static x => x.Id).ValueGeneratedNever();
            e.Property(static x => x.Command).HasMaxLength(AuditTableEntry.MaxTextLength);
            e.Property(static x => x.UserId).HasMaxLength(AuditTableEntry.MaxUserLength);
            e.Property(static x => x.GroupId).HasMaxLength(AuditTableEntry.MaxUserLength);
            e.Property(static x => x.Outcome).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(static x => x.Reason).HasMaxLength(AuditTableEntry.MaxTextLength);
            e.Property(static x => x.TraceId).HasMaxLength(32).IsUnicode(false);
            e.HasIndex(static x => x.StartedAt);
            e.HasIndex(static x => new { x.UserId, x.StartedAt });
        });
        return model;
    }

    private sealed class Writer<TContext>(IServiceScopeFactory scopes) : IAuditWriter
        where TContext : DbContext
    {
        public async ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TContext>();
            if (context.Model.FindEntityType(typeof(AuditTableEntry)) is null)
            {
                throw new InvalidOperationException($"'{typeof(TContext).Name}' has no audit table. Call modelBuilder.AddAuditTable() in OnModelCreating and add a migration.");
            }

            context.Add(new AuditTableEntry(entry));
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
