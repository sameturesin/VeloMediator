namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>
/// The transactions that <see cref="UnitOfWork"/> has begun in one scope. A command may send a command that uses another database, so there
/// can be several, one inside the other. The innermost one is the current one.
/// </summary>
internal sealed class CurrentTransaction : ICurrentTransaction
{
    private readonly Stack<List<Func<Task>>> _open = [];

    public bool IsOpen => _open.Count > 0;

    public void AfterCommit(Func<Task> action)
    {
        if (!_open.TryPeek(out var actions))
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        actions.Add(action);
    }

    public void Begin() => _open.Push([]);

    /// <summary>The changes were taken back.</summary>
    public void Forget() => _open.Peek().Clear();

    /// <summary>Closes the transaction and runs what is left to do. An error does not stop the other actions.</summary>
    public async Task End()
    {
        List<Exception> errors = [];
        foreach (var action in _open.Pop())
        {
            try
            {
                await action().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // It is thrown below.
            catch (Exception e)
#pragma warning restore CA1031
            {
                errors.Add(e);
            }
        }

        if (errors.Count > 0)
        {
            throw errors.Count == 1 ? errors[0] : new AggregateException(errors);
        }
    }
}
