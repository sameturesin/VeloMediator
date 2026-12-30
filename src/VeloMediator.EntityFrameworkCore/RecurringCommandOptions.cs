namespace VeloMediator.EntityFrameworkCore;

/// <summary>Settings of one recurring command.</summary>
public sealed class RecurringCommandOptions
{
    /// <summary>The time zone of the schedule. The default is UTC.</summary>
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Utc;

    /// <summary>How often a run is tried before it is given up. Then the schedule goes on with the next time. The default is 3.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>The pause after the first failed attempt. It doubles with each one. The default is 1 minute.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long one attempt may take. The default is 1 hour. Then it is canceled and counts as failed. <see cref="Timeout.InfiniteTimeSpan"/>
    /// turns the limit off.
    /// </summary>
    public TimeSpan TimeLimit { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// A run that could not start for this long is left out, for example because no server was running. The default is null: the command
    /// then runs as soon as possible, once, however many runs were missed.
    /// </summary>
    public TimeSpan? SkipAfter { get; set; }

    /// <summary>
    /// The user that the command sees in <see cref="VeloMediator.Behaviors.IRequestUser"/>, for example <c>system</c>. The service must then
    /// implement <see cref="VeloMediator.Behaviors.IRestorableRequestUser"/>. The default is null: nobody is signed in.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>The group that the command sees, or null. See <see cref="UserId"/>.</summary>
    public string? GroupId { get; set; }

    /// <summary>How long another server waits after a crash. A running command extends it all the time.</summary>
    internal TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(1);

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(TimeZone);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxAttempts, 1, nameof(MaxAttempts));
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryDelay, TimeSpan.Zero, nameof(RetryDelay));
        if (TimeLimit != Timeout.InfiniteTimeSpan)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(TimeLimit, TimeSpan.Zero, nameof(TimeLimit));
        }

        if (SkipAfter is { } skip)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(skip, TimeSpan.Zero, nameof(SkipAfter));
        }
    }
}
