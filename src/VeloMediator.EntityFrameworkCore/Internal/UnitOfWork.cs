using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>Runs work in a transaction, with the retries that the context is configured for.</summary>
internal static class UnitOfWork
{
    public static async Task<T> Run<T>(Database database, DbContext context, IServiceProvider services, Func<CancellationToken, ValueTask<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            return await Join(database, context, services, work, succeeded, cancellationToken).ConfigureAwait(false);
        }

        var current = services.GetRequiredService<CurrentTransaction>();
        current.Begin();
        try
        {
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(
                0,
                async (_, _, ct) => await Attempt(database, context, services, current, work, succeeded, ct).ConfigureAwait(false),
                null,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            database.Interceptor.Forget(context);
            await current.End().ConfigureAwait(false); // not in the attempt, because an error here must not repeat the command
        }
    }

    private static async Task<T> Attempt<T>(Database database, DbContext context, IServiceProvider services, CurrentTransaction current, Func<CancellationToken, ValueTask<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken)
    {
        var state = database.Interceptor.StateOf(context);
        (state.Services, state.InnerFailed, state.HasNewMessages) = (services, false, false);
        var (committed, outcomeUnknown) = (false, false);
        try
        {
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var result = await work(cancellationToken).ConfigureAwait(false);
                if (!succeeded(result))
                {
                    return result; // leaving without a commit takes everything back
                }

                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (state.InnerFailed)
                {
                    throw new InvalidOperationException("A command that was sent inside this command failed, but this command reported success. Both share one transaction, so nothing was saved. Pass the failure on, or do not send commands from handlers.");
                }

                cancellationToken.ThrowIfCancellationRequested(); // the last moment at which taking everything back is certain
                await Commit(transaction, () => outcomeUnknown = true).ConfigureAwait(false);
                committed = true;
                database.Interceptor.Committed(context);
                return result;
            }
        }
        finally
        {
            if (!committed)
            {
                // The database has forgotten the changes, so the context must too. Otherwise the next attempt, or the next command in
                // this scope, would save them.
                context.ChangeTracker.Clear();
                state.Unplaced.Clear();
                if (!outcomeUnknown)
                {
                    current.Forget();
                }
            }
        }
    }

    // Not cancelable, because an interrupted commit may have happened or not.
    private static async Task Commit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, Action outcomeUnknown)
    {
        try
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (!WasRefused(e))
        {
            outcomeUnknown();
            throw new CommitOutcomeUnknownException(e);
        }
    }

    // Class 40 is "rolled back" and class 23 a constraint that is checked at the end. Everything else, above all a lost connection, says
    // nothing about what the server did.
    private static bool WasRefused(Exception exception) => exception is DbException { SqlState: ['4', '0', ..] or ['2', '3', ..] };

    /// <summary>A command inside a command, or inside a transaction that the application has begun itself.</summary>
    private static async Task<T> Join<T>(Database database, DbContext context, IServiceProvider services, Func<CancellationToken, ValueTask<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken)
    {
        var state = database.Interceptor.StateOf(context);
        var outer = state.Services;
        state.Services = services;
        var done = false;
        try
        {
            var result = await work(cancellationToken).ConfigureAwait(false);
            done = succeeded(result);
            if (done)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            state.InnerFailed |= !done;
            state.Services = outer;
            if (outer is null)
            {
                database.Interceptor.Forget(context);
            }
        }
    }
}
