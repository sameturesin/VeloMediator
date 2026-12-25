using ModularSample.Kernel;
using VeloMediator;

namespace ModularSample.Billing;

[MediatorModule]
public sealed partial class BillingModule;

public sealed record SendInvoice(int OrderId) : ICommand<Result<string>>, IAudited;

internal sealed class SendInvoiceHandler : IRequestHandler<SendInvoice, Result<string>>
{
    public ValueTask<Result<string>> Handle(SendInvoice request, CancellationToken cancellationToken) => new($"INV-{request.OrderId}");
}
