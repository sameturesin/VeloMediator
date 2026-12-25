namespace VeloMediator;

/// <summary>The queue of notifications with <see cref="PublishStrategy.Background"/>.</summary>
public sealed class BackgroundOptions
{
    /// <summary>How many notifications may wait. When the queue is full, <c>Publish</c> waits. The default is 1000.</summary>
    public int Capacity
    {
        get;
        set => field = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The capacity must be at least 1.");
    } = 1000;

    /// <summary>
    /// How long the application waits at shutdown until the queue is empty. The default is 30 seconds. The host has a limit of its own
    /// for the whole shutdown, <c>HostOptions.ShutdownTimeout</c>, which also applies.
    /// </summary>
    public TimeSpan ShutdownTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
