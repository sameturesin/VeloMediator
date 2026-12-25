using ModularSample.Kernel;
using ModularSample.Orders;
using VeloMediator;

namespace ModularSample.Billing;

[MediatorModule]
public sealed partial class BillingModule;

public sealed record SendInvoice(int OrderId) : ICommand<Result<string>>, IAudited;

internal sealed class SendInvoiceHandler : IRequestHandler<SendInvoice, Result<string>>
{
    public ValueTask<Result<string>> Handle(SendInvoice request, CancellationToken cancellationToken) => new($"INV-{request.OrderId}");
}

internal sealed class NoteOpenAmount(ActivityLog log) : INotificationHandler<OrderPlaced>
{
    public ValueTask Handle(OrderPlaced notification, CancellationToken cancellationToken)
    {
        log.Add(FormattableString.Invariant($"billing: order {notification.OrderId} is open"));
        return default;
    }
}
