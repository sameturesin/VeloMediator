using VeloMediator.Behaviors;

namespace Shop.Api;

/// <summary>A real application writes to a table that nobody can change afterwards.</summary>
internal sealed partial class AuditToLog(ILogger<AuditToLog> logger) : IAuditWriter
{
    public ValueTask Write(AuditEntry entry, CancellationToken cancellationToken)
    {
        LogEntry(entry);
        return default;
    }

    [LoggerMessage(1, LogLevel.Information, "Audit: {Entry}")]
    private partial void LogEntry(AuditEntry entry);
}
