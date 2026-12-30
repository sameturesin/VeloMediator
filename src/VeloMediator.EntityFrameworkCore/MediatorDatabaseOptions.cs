using System.Reflection;
using System.Text.Json;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>Settings for one <c>DbContext</c>.</summary>
public sealed class MediatorDatabaseOptions
{
    internal HashSet<Assembly> Assemblies { get; } = [];

    /// <summary>
    /// Needed only with several contexts. This one is used for the commands and the handlers of outbox messages in the project of
    /// <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">Any type of the project, for example its module class.</typeparam>
    /// <returns>These options.</returns>
    public MediatorDatabaseOptions ForProjectOf<T>()
    {
        Assemblies.Add(typeof(T).Assembly);
        return this;
    }

    /// <summary>How stored messages and responses are written. The default is that of <c>System.Text.Json</c>.</summary>
    public JsonSerializerOptions Json { get; set; } = new();

    /// <summary>
    /// Does this process deliver messages, run recurring commands and delete old entries? The default is true. Several servers may do it at the same time. Turn it
    /// off in programs that only write, such as a migration tool.
    /// </summary>
    public bool RunWorker { get; set; } = true;

    /// <summary>How many messages this process delivers at the same time. The default is 4.</summary>
    public int Parallelism { get; set; } = 4;

    /// <summary>
    /// How often the worker looks for messages of other servers and for repetitions. The default is 2 seconds. Messages of the own process
    /// are delivered right after the commit.
    /// </summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long one delivery may take, with all handlers of the message. The default is 5 minutes. Then the handlers are canceled. After a
    /// crash, another server takes over when this time is over.
    /// </summary>
    public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>After how many failed attempts a message is given up. The default is 10.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>The pause after the first failed attempt. It doubles with each one, and a random part is added. The default is 5 seconds.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The longest pause between two attempts. The default is 1 hour.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long delivered messages are kept. The default is 7 days. Messages that were given up are never deleted.</summary>
    public TimeSpan KeepDelivered { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How long a repeated command gets the stored response. The default is 1 day. Afterwards it runs again.</summary>
    public TimeSpan KeepResponses { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// How long the entries of <see cref="AuditTableExtensions.AddAuditTable"/> are kept. The default is null: nothing is deleted, because
    /// how long they are needed is a decision of the application.
    /// </summary>
    public TimeSpan? KeepAudit { get; set; }

    /// <summary>5 s, 10 s, 20 s and so on, plus up to a quarter, so that messages that failed together do not return together.</summary>
    internal TimeSpan PauseAfter(int attempts)
    {
        var pause = Math.Min(RetryDelay.TotalSeconds * Math.Pow(2, attempts - 1), MaxRetryDelay.TotalSeconds);
#pragma warning disable CA5394 // Not a secret.
        return TimeSpan.FromSeconds(pause * (1 + (Random.Shared.NextDouble() / 4)));
#pragma warning restore CA5394
    }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Parallelism, 1, nameof(Parallelism));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxAttempts, 1, nameof(MaxAttempts));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(PollingInterval, TimeSpan.Zero, nameof(PollingInterval));
        ArgumentOutOfRangeException.ThrowIfLessThan(Lease, TimeSpan.FromSeconds(1), nameof(Lease));
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryDelay, TimeSpan.Zero, nameof(RetryDelay));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxRetryDelay, RetryDelay, nameof(MaxRetryDelay));
        if (KeepAudit is { } keep)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(keep, TimeSpan.Zero, nameof(KeepAudit));
        }
    }
}
