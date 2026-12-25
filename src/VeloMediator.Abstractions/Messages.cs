namespace VeloMediator;

/// <summary>A message that is handled by exactly one handler and produces a <typeparamref name="TResponse"/>.</summary>
/// <typeparam name="TResponse">The type of the response. Use <see cref="Unit"/> when there is nothing to return.</typeparam>
/// <remarks>
/// The type parameter is deliberately invariant. With a covariant one, <c>Send&lt;object&gt;(IRequest&lt;string&gt;)</c>
/// would compile and then fail at run time.
/// </remarks>
public interface IRequest<TResponse>;

/// <summary>A request that changes state.</summary>
/// <typeparam name="TResponse">The type of the response.</typeparam>
public interface ICommand<TResponse> : IRequest<TResponse>;

/// <summary>A request that only reads.</summary>
/// <typeparam name="TResponse">The type of the response.</typeparam>
public interface IQuery<TResponse> : IRequest<TResponse>;
