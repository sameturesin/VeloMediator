using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>
/// The few statements that EF Core cannot express: insert unless it exists, and lock rows but skip those that others have locked.
/// Table and column names come from the model, so naming conventions of the application work.
/// </summary>
internal abstract class Dialect
{
    private static readonly Dialect s_sqlServer = new SqlServerDialect();
    private static readonly Dialect s_postgreSql = new PostgreSqlDialect();

    public static Dialect Of(DbContext context) => context.Database.ProviderName switch
    {
        "Microsoft.EntityFrameworkCore.SqlServer" => s_sqlServer,
        "Npgsql.EntityFrameworkCore.PostgreSQL" => s_postgreSql,
        var name => throw new NotSupportedException($"The outbox, the inbox and idempotent commands work with SQL Server and PostgreSQL, not with '{name}'."),
    };

    /// <summary>False when the entry exists. Waits while another transaction is adding the same one.</summary>
    public async Task<bool> TryAddIdempotency(DbContext context, byte[] id, byte[] content, string command, CancellationToken cancellationToken)
    {
        var t = new Table(context, typeof(IdempotencyEntry));
        return await Insert(context, $"{t.Name} ({t[nameof(IdempotencyEntry.Id)]}, {t[nameof(IdempotencyEntry.ContentHash)]}, {t[nameof(IdempotencyEntry.Command)]}, {t[nameof(IdempotencyEntry.CreatedAt)]})", $"{{0}}, {{1}}, {{2}}, {Now}", [id, content, command], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>False when the handler has already handled the message. Waits while another transaction is adding the same entry.</summary>
    public async Task<bool> TryAddInbox(DbContext context, Guid message, string handler, CancellationToken cancellationToken)
    {
        var t = new Table(context, typeof(InboxEntry));
        return await Insert(context, $"{t.Name} ({t[nameof(InboxEntry.MessageId)]}, {t[nameof(InboxEntry.Handler)]}, {t[nameof(InboxEntry.HandledAt)]})", $"{{0}}, {{1}}, {Now}", [message, handler], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Locks due messages until the end of the transaction. Rows that another worker has locked are skipped, not waited for.</summary>
    public Task<List<OutboxEntry>> LockDue(DbContext context, int count, CancellationToken cancellationToken)
        => context.Set<OutboxEntry>().FromSqlRaw(SelectDue(new Table(context, typeof(OutboxEntry))), count).AsNoTracking().ToListAsync(cancellationToken);

    protected abstract string Now { get; }

    protected abstract string SelectDue(Table outbox);

    protected abstract string InsertUnlessExists(string into, string values);

    private async Task<bool> Insert(DbContext context, string into, string values, object[] parameters, CancellationToken cancellationToken)
        => await context.Database.ExecuteSqlRawAsync(InsertUnlessExists(into, values), parameters, cancellationToken).ConfigureAwait(false) == 1;

    protected sealed class Table
    {
        private readonly IEntityType _type;
        private readonly StoreObjectIdentifier _table;
        private readonly ISqlGenerationHelper _sql;

        public Table(DbContext context, Type entity)
        {
            _type = context.Model.FindEntityType(entity) ?? throw new InvalidOperationException(
                $"'{context.GetType().Name}' has no table for {entity.Name}. Call modelBuilder.AddMediatorTables() in OnModelCreating and add a migration.");
            _table = StoreObjectIdentifier.Table(_type.GetTableName()!, _type.GetSchema());
            _sql = context.GetService<ISqlGenerationHelper>();
        }

        public string Name => _sql.DelimitIdentifier(_table.Name, _table.Schema);

        public string this[string property] => _sql.DelimitIdentifier(_type.FindProperty(property)!.GetColumnName(_table)!);
    }

    private sealed class PostgreSqlDialect : Dialect
    {
        protected override string Now => "now()";

        protected override string SelectDue(Table outbox)
            => $"SELECT * FROM {outbox.Name} WHERE {outbox[nameof(OutboxEntry.DueAt)]} <= now() ORDER BY {outbox[nameof(OutboxEntry.DueAt)]}, {outbox[nameof(OutboxEntry.Id)]} LIMIT {{0}} FOR UPDATE SKIP LOCKED";

        // A violated key would make the whole transaction unusable, so it must not happen.
        protected override string InsertUnlessExists(string into, string values) => $"INSERT INTO {into} VALUES ({values}) ON CONFLICT DO NOTHING";
    }

    private sealed class SqlServerDialect : Dialect
    {
        protected override string Now => "SYSDATETIMEOFFSET()";

        protected override string SelectDue(Table outbox)
            => $"SELECT TOP ({{0}}) * FROM {outbox.Name} WITH (UPDLOCK, READPAST, ROWLOCK) WHERE {outbox[nameof(OutboxEntry.DueAt)]} <= SYSDATETIMEOFFSET() ORDER BY {outbox[nameof(OutboxEntry.DueAt)]}, {outbox[nameof(OutboxEntry.Id)]}";

        // "WHERE NOT EXISTS" would need a range lock, which also stops commands with other keys. A violated key locks only itself, and the
        // transaction stays usable. 2601 and 2627 are the two numbers of that error.
        protected override string InsertUnlessExists(string into, string values)
            => $"BEGIN TRY INSERT INTO {into} VALUES ({values}); END TRY BEGIN CATCH IF ERROR_NUMBER() NOT IN (2601, 2627) OR XACT_STATE() = -1 THROW; END CATCH";
    }
}
