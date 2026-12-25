using System.Security.Claims;
using VeloMediator.Behaviors;

namespace Shop.Api;

/// <summary>Tells the behaviors who sends a request. The sample has no sign-in, so there is nobody yet.</summary>
internal sealed class HttpUser(IHttpContextAccessor accessor) : IRequestUser
{
    public string? UserId => accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);

    public string? GroupId => accessor.HttpContext?.User.FindFirstValue(ClaimTypes.GroupSid);
}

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
