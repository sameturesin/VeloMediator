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
    public const string PositionSequence = "OutboxPositions";

    /// <summary>How many messages of one save share a number of the sequence.</summary>
    public const int PositionsPerNumber = 1 << 16;

    private static readonly Dialect s_sqlServer = new SqlServerDialect();
    private static readonly Dialect s_postgreSql = new PostgreSqlDialect();

    public static Dialect Of(DbContext context) => context.Database.ProviderName switch
    {
        "Microsoft.EntityFrameworkCore.SqlServer" => s_sqlServer,
        "Npgsql.EntityFrameworkCore.PostgreSQL" => s_postgreSql,
        var name => throw new NotSupportedException($"The outbox, the inbox, idempotent and recurring commands work with SQL Server and PostgreSQL, not with '{name}'."),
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

    /// <summary>False when the recurring command is already in the table.</summary>
    public async Task<bool> TryAddRecurring(DbContext context, string name, string schedule, DateTimeOffset first, CancellationToken cancellationToken)
    {
        var t = new Table(context, typeof(RecurringCommandEntry));
        return await Insert(context, $"{t.Name} ({t[nameof(RecurringCommandEntry.Name)]}, {t[nameof(RecurringCommandEntry.Schedule)]}, {t[nameof(RecurringCommandEntry.PlannedFor)]}, {t[nameof(RecurringCommandEntry.DueAt)]}, {t[nameof(RecurringCommandEntry.Attempts)]})", "{0}, {1}, {2}, {2}, 0", [name, schedule, first], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Locks due messages until the end of the transaction. Rows that another worker has locked are skipped, not waited for.</summary>
    public Task<List<OutboxEntry>> LockDue(DbContext context, int count, CancellationToken cancellationToken)
        => context.Set<OutboxEntry>().FromSqlRaw(SelectDue(new Table(context, typeof(OutboxEntry))), count).AsNoTracking().ToListAsync(cancellationToken);

    /// <summary>
    /// A number that is higher than that of every save before, whichever server it was on. A clock cannot promise this, and an identity
    /// column does not promise in which order the rows of one statement get their values.
    /// </summary>
    public string SelectNumber(DbContext context)
    {
        var sequence = context.Model.GetSequences().FirstOrDefault(static s => s.Name == PositionSequence) ?? throw new InvalidOperationException(
            $"'{context.GetType().Name}' has no sequence '{PositionSequence}'. Call modelBuilder.AddMediatorTables() in OnModelCreating and add a migration.");
        return Next(context.GetService<ISqlGenerationHelper>().DelimitIdentifier(sequence.Name, sequence.Schema));
    }

    protected abstract string Now { get; }

    protected abstract string Next(string sequence);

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

        // The first undelivered message of the key, and not "there is no earlier one": that looks for any row at all, which PostgreSQL finds
        // cheap without an index when its statistics are old, and then it reads the table again for each waiting message. The order below
        // is the one of the index. A message that was given up is undelivered, so it holds back the later ones.
        protected override string SelectDue(Table outbox)
        {
            var (key, delivered, position) = (outbox[nameof(OutboxEntry.OrderingKey)], outbox[nameof(OutboxEntry.DeliveredAt)], outbox[nameof(OutboxEntry.Position)]);
            var isNext = $"(o.{key} IS NULL OR o.{position} <= (SELECT p.{position} FROM {outbox.Name} p WHERE p.{key} = o.{key} AND p.{delivered} IS NULL ORDER BY p.{key}, p.{delivered}, p.{position} LIMIT 1))";
            return $"SELECT o.* FROM {outbox.Name} o WHERE o.{outbox[nameof(OutboxEntry.DueAt)]} <= now() AND {isNext} ORDER BY o.{outbox[nameof(OutboxEntry.DueAt)]}, o.{outbox[nameof(OutboxEntry.Id)]} LIMIT {{0}} FOR UPDATE OF o SKIP LOCKED";
        }

        protected override string Next(string sequence) => $"SELECT nextval('{sequence.Replace("'", "''", StringComparison.Ordinal)}') AS \"Value\"";

        // A violated key would make the whole transaction unusable, so it must not happen.
        protected override string InsertUnlessExists(string into, string values) => $"INSERT INTO {into} VALUES ({values}) ON CONFLICT DO NOTHING";
    }

    private sealed class SqlServerDialect : Dialect
    {
        protected override string Now => "SYSDATETIMEOFFSET()";

        // The messages before are read without waiting, also when a command has not committed them yet: READPAST would overlook a message
        // that another worker is just taking, and a shared lock would stop the worker until that command ends. Seeing too much is
        // harmless here. A message looks delivered only when its handlers have finished.
        // A message that was given up is still undelivered, so it holds back the later ones.
        protected override string SelectDue(Table outbox)
            => $"SELECT TOP ({{0}}) o.* FROM {outbox.Name} o WITH (UPDLOCK, READPAST, ROWLOCK) WHERE o.{outbox[nameof(OutboxEntry.DueAt)]} <= SYSDATETIMEOFFSET() AND (o.{outbox[nameof(OutboxEntry.OrderingKey)]} IS NULL OR NOT EXISTS (SELECT 1 FROM {outbox.Name} p WITH (READUNCOMMITTED) WHERE p.{outbox[nameof(OutboxEntry.OrderingKey)]} = o.{outbox[nameof(OutboxEntry.OrderingKey)]} AND p.{outbox[nameof(OutboxEntry.DeliveredAt)]} IS NULL AND p.{outbox[nameof(OutboxEntry.Position)]} < o.{outbox[nameof(OutboxEntry.Position)]})) ORDER BY o.{outbox[nameof(OutboxEntry.DueAt)]}, o.{outbox[nameof(OutboxEntry.Id)]}";

        protected override string Next(string sequence) => $"SELECT NEXT VALUE FOR {sequence} AS Value";

        // "WHERE NOT EXISTS" would need a range lock, which also stops commands with other keys. A violated key locks only itself, and the
        // transaction stays usable. 2601 and 2627 are the two numbers of that error.
        protected override string InsertUnlessExists(string into, string values)
            => $"BEGIN TRY INSERT INTO {into} VALUES ({values}); END TRY BEGIN CATCH IF ERROR_NUMBER() NOT IN (2601, 2627) OR XACT_STATE() = -1 THROW; END CATCH";
    }
}
