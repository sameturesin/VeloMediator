using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Testing;

/// <summary>Remembers the messages of a real pipeline. Add it with <see cref="MediatorTestingExtensions.RecordMessages"/>.</summary>
public sealed class MessageRecorder : MessageLog
{
    internal void Add(object message, bool isPublished) => Record(message, isPublished);
}

/// <summary>Helpers for tests that run handlers in their real pipeline.</summary>
public static class MediatorTestingExtensions
{
    /// <summary>
    /// Records every message that is sent or published. They still reach their handlers. Call it after <c>AddMediator</c>, and resolve
    /// the <see cref="MessageRecorder"/> from the provider.
    /// </summary>
    /// <param name="services">The services of the test.</param>
    /// <returns>The services.</returns>
    /// <exception cref="InvalidOperationException"><c>AddMediator</c> was not called before.</exception>
    public static IServiceCollection RecordMessages(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var original = services.LastOrDefault(static s => s.ServiceType == typeof(IMediator))?.ImplementationType
            ?? throw new InvalidOperationException("Call AddMediator before RecordMessages.");
        services.AddSingleton<MessageRecorder>();
        foreach (var type in new[] { typeof(IMediator), typeof(ISender), typeof(IPublisher) })
        {
            services.AddTransient(type, p => new RecordingMediator((IMediator)ActivatorUtilities.CreateInstance(p, original), p.GetRequiredService<MessageRecorder>()));
        }

        return services;
    }

    /// <summary>Sends a request in a scope of its own, as a web request does.</summary>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="provider">The root provider, for example that of a <c>WebApplicationFactory</c>.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the test.</param>
    /// <returns>The response.</returns>
    public static async Task<TResponse> SendInScope<TResponse>(this IServiceProvider provider, IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads all items of a stream query in a scope of its own.</summary>
    /// <typeparam name="T">The items.</typeparam>
    /// <param name="provider">The root provider.</param>
    /// <param name="query">The query.</param>
    /// <param name="cancellationToken">The token of the test.</param>
    /// <returns>The items.</returns>
    public static async Task<IReadOnlyList<T>> StreamInScope<T>(this IServiceProvider provider, IStreamQuery<T> query, CancellationToken cancellationToken = default)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Stream(query, cancellationToken).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Publishes a notification in a scope of its own.</summary>
    /// <typeparam name="TNotification">The notification.</typeparam>
    /// <param name="provider">The root provider.</param>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">The token of the test.</param>
    /// <returns>A task that ends as the strategy of the notification says.</returns>
    public static async Task PublishInScope<TNotification>(this IServiceProvider provider, TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(notification, cancellationToken).ConfigureAwait(false);
    }

    private sealed class RecordingMediator(IMediator inner, MessageRecorder recorder) : IMediator
    {
        public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => inner.Send(Note(request), cancellationToken);

        public ValueTask<object?> Send(object request, CancellationToken cancellationToken = default) => inner.Send(Note(request), cancellationToken);

        public IAsyncEnumerable<T> Stream<T>(IStreamQuery<T> query, CancellationToken cancellationToken = default) => inner.Stream(Note(query), cancellationToken);

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification => inner.Publish(Note(notification, isPublished: true), cancellationToken);

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default) => inner.Publish(Note(notification, isPublished: true), cancellationToken);

        private T Note<T>(T message, bool isPublished = false, [CallerArgumentExpression(nameof(message))] string? name = null)
        {
            ArgumentNullException.ThrowIfNull(message, name);
            recorder.Add(message, isPublished);
            return message;
        }
    }
}
