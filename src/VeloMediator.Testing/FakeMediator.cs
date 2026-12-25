using System.Collections.Concurrent;

namespace VeloMediator.Testing;

/// <summary>
/// Stands in for the mediator in a unit test. It answers with prepared responses and remembers what it received. No handler and no
/// behavior runs.
/// </summary>
/// <example>
/// <code>
/// var mediator = new FakeMediator();
/// mediator.Setup((GetOrder query) => new Order(query.Id));
/// await new OrdersController(mediator).Get(7);
/// mediator.ShouldHaveSent&lt;GetOrder&gt;(query => query.Id == 7);
/// </code>
/// </example>
public sealed class FakeMediator : MessageLog, IMediator
{
    private readonly ConcurrentDictionary<Type, object> _answers = [];

    /// <summary>Prepares the response to a type of request. A second call for the same type replaces the first.</summary>
    /// <typeparam name="TRequest">The exact type of the request.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="answer">Creates the response. It may also throw.</param>
    /// <returns>This mediator.</returns>
    public FakeMediator Setup<TRequest, TResponse>(Func<TRequest, TResponse> answer)
        where TRequest : IRequest<TResponse>
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Setup<TRequest, TResponse>((request, _) => new(answer(request)));
    }

    /// <summary>Prepares the response to a type of request.</summary>
    /// <typeparam name="TRequest">The exact type of the request.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="answer">Creates the response. It receives the token of the call.</param>
    /// <returns>This mediator.</returns>
    public FakeMediator Setup<TRequest, TResponse>(Func<TRequest, CancellationToken, ValueTask<TResponse>> answer)
        where TRequest : IRequest<TResponse>
    {
        ArgumentNullException.ThrowIfNull(answer);
        _answers[typeof(TRequest)] = new Answer<TResponse>((request, token) => answer((TRequest)request, token));
        return this;
    }

    /// <summary>Prepares the items of a type of stream query.</summary>
    /// <typeparam name="TQuery">The exact type of the query.</typeparam>
    /// <typeparam name="T">The items.</typeparam>
    /// <param name="answer">Creates the items.</param>
    /// <returns>This mediator.</returns>
    public FakeMediator SetupStream<TQuery, T>(Func<TQuery, IEnumerable<T>> answer)
        where TQuery : IStreamQuery<T>
    {
        ArgumentNullException.ThrowIfNull(answer);
        _answers[typeof(TQuery)] = (Func<object, IEnumerable<T>>)(query => answer((TQuery)query));
        return this;
    }

    /// <inheritdoc />
    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Record(request, isPublished: false);
        cancellationToken.ThrowIfCancellationRequested();
        return _answers.TryGetValue(request.GetType(), out var answer) ? ((Answer<TResponse>)answer).Create(request, cancellationToken)
            : typeof(TResponse) == typeof(Unit) ? default // there is nothing to prepare
            : throw NotPrepared(request, "Setup");
    }

    /// <inheritdoc />
    public ValueTask<object?> Send(object request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Record(request, isPublished: false);
        cancellationToken.ThrowIfCancellationRequested();
        return _answers.TryGetValue(request.GetType(), out var answer) && answer is IAnswer untyped ? untyped.CreateObject(request, cancellationToken)
            : request is IRequest<Unit> ? new(Unit.Value)
            : throw NotPrepared(request, "Setup");
    }

    /// <inheritdoc />
    public IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        Record(query, isPublished: false);
        return _answers.TryGetValue(query.GetType(), out var answer) ? ((Func<object, IEnumerable<T>>)answer)(query).ToAsyncEnumerable() : throw NotPrepared(query, "SetupStream");
    }

    /// <inheritdoc />
    public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification => Publish((object)notification, cancellationToken);

    /// <inheritdoc />
    public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification is not INotification)
        {
            throw new ArgumentException($"'{notification.GetType()}' is not a notification.", nameof(notification));
        }

        Record(notification, isPublished: true);
        cancellationToken.ThrowIfCancellationRequested();
        return default;
    }

    private static InvalidOperationException NotPrepared(object message, string method)
        => new($"The fake mediator has no response to '{message.GetType()}'. Prepare one: mediator.{method}(({message.GetType().Name} message) => ...).");

    private interface IAnswer
    {
        ValueTask<object?> CreateObject(object request, CancellationToken cancellationToken);
    }

    private sealed class Answer<TResponse>(Func<object, CancellationToken, ValueTask<TResponse>> create) : IAnswer
    {
        public ValueTask<TResponse> Create(object request, CancellationToken cancellationToken) => create(request, cancellationToken);

        public async ValueTask<object?> CreateObject(object request, CancellationToken cancellationToken) => await create(request, cancellationToken).ConfigureAwait(false);
    }
}
