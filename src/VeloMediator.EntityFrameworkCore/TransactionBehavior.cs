using VeloMediator.EntityFrameworkCore.Internal;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>
/// Runs each command in one database transaction. It saves and commits when the command succeeds, and takes everything back when the
/// command fails or throws. Add it after all behaviors except <see cref="IdempotencyBehavior{TRequest,TResponse}"/>.
/// </summary>
/// <remarks>
/// With <c>EnableRetryOnFailure</c>, the handler runs again after a transient error, with an empty change tracker. A command that is sent
/// inside another one joins its transaction.
/// </remarks>
/// <typeparam name="TRequest">The type of the command.</typeparam>
/// <typeparam name="TResponse">The type of the response. A failure is recognized through <see cref="IHasFailure"/>.</typeparam>
public sealed class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    private readonly Database _database;
    private readonly IServiceProvider _services;

    /// <summary>Creates the behavior.</summary>
    /// <param name="services">The scope of the command.</param>
    public TransactionBehavior(IServiceProvider services)
    {
        _services = services;
        _database = DatabaseServices.Find(services, typeof(TRequest));
    }

    /// <inheritdoc />
    public async ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => await UnitOfWork.Run(
            _database,
            _database.Resolve(_services),
            _services,
            ct => next.Invoke(request, ct),
            static response => response is not IHasFailure { Failure: not null },
            cancellationToken).ConfigureAwait(false);
}
