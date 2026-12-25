using Proto.Shared;
using VeloMediator;

namespace Proto.Billing;

[MediatorModule]
public sealed partial class BillingModule;
public sealed record GetInvoice(int Id) : IQuery<Result<string>>;
internal sealed class GetInvoiceHandler : IRequestHandler<GetInvoice, Result<string>> { public ValueTask<Result<string>> Handle(GetInvoice q, CancellationToken ct) => new(new Result<string>("invoice", null)); }
