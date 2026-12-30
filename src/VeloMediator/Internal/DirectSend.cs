using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace VeloMediator.Internal;

/// <summary>What intercepted <c>Send</c> and <c>Publish</c> calls run. Infrastructure for generated code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class DirectSend
{
    /// <summary>
    /// Sends a request whose type is known at compile time. The caller is not generic, so the compiler can compute the place in the
    /// table in advance. A sender that is not the mediator of this library, such as a fake one in a test, is called normally, and so is
    /// any sender with a request of a derived type.
    /// </summary>
    /// <typeparam name="TRequest">The type of the request.</typeparam>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="sender">The sender of the original call.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The response.</returns>
    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<TResponse> Send<TRequest, TResponse>(ISender sender, IRequest<TResponse> request, CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
        => sender is Mediator mediator && request is not null && request.GetType() == typeof(TRequest) && !Telemetry.IsOn && DispatchTable.TryFind(mediator.Table, typeof(TRequest)) is DispatchEntry<TResponse> entry
            ? entry.First.InvokeRequest(mediator.Services, request, cancellationToken)
            : sender.Send(request!, cancellationToken);

    /// <summary>
    /// Sends a request whose type only the running program knows, such as one in a variable of the type <c>IRequest&lt;T&gt;</c>. What it
    /// saves is the call of a generic method through an interface, for which .NET searches the address every time.
    /// </summary>
    /// <typeparam name="TResponse">The response.</typeparam>
    /// <param name="sender">The sender of the original call.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>The response.</returns>
    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<TResponse> SendAny<TResponse>(ISender sender, IRequest<TResponse> request, CancellationToken cancellationToken)
        => sender is Mediator mediator && request is not null && !Telemetry.IsOn && DispatchTable.TryFind(mediator.Table, request.GetType()) is DispatchEntry<TResponse> entry
            ? entry.First.InvokeRequest(mediator.Services, request, cancellationToken)
            : sender.Send(request!, cancellationToken);

    /// <summary>Publishes a notification whose type is known at compile time.</summary>
    /// <typeparam name="TNotification">The type of the notification.</typeparam>
    /// <param name="publisher">The publisher of the original call.</param>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>A task that ends as the strategy of the notification says.</returns>
    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask Publish<TNotification>(IPublisher publisher, TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification
        => publisher is Mediator mediator && notification is not null && notification.GetType() == typeof(TNotification) && !Telemetry.IsOn && DispatchTable.TryFind(mediator.Table, typeof(TNotification)) is NotificationEntry<TNotification> entry
            ? entry.Publish(mediator.Services, notification, cancellationToken)
            : publisher.Publish(notification!, cancellationToken);

    /// <summary>Publishes a notification whose type only the running program knows.</summary>
    /// <typeparam name="TNotification">The type of the variable that holds the notification.</typeparam>
    /// <param name="publisher">The publisher of the original call.</param>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    /// <returns>A task that ends as the strategy of the notification says.</returns>
    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask PublishAny<TNotification>(IPublisher publisher, TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification
        => !typeof(TNotification).IsValueType && publisher is Mediator mediator && notification is not null && !Telemetry.IsOn && DispatchTable.TryFind(mediator.Table, notification.GetType()) is { } entry
            ? entry.PublishObject(mediator.Services, notification, cancellationToken)
            : publisher.Publish(notification!, cancellationToken);
}
