namespace VeloMediator;

/// <summary>
/// Tells other behaviors about the database transaction of the current scope. <c>AddMediatorDatabase</c> of
/// <c>VeloMediator.EntityFrameworkCore</c> registers it. Caching uses it, so that an old response cannot return to the cache before the
/// commit. If you write a transaction behavior of your own, implement it and register it as scoped.
/// </summary>
public interface ICurrentTransaction
{
    /// <summary>True while a transaction is open whose changes nobody else can see yet.</summary>
    bool IsOpen { get; }

    /// <summary>
    /// Runs the action after the commit, before the outermost command returns. It does not run when the changes are taken back. Call it only
    /// while <see cref="IsOpen"/> is true.
    /// </summary>
    /// <param name="action">What to do. It should not throw, because the changes are saved already.</param>
    void AfterCommit(Func<Task> action);
}
