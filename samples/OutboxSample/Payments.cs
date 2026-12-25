using Microsoft.EntityFrameworkCore;
using VeloMediator;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;

namespace OutboxSample;

[MediatorModule]
public sealed partial class PaymentsModule;

public sealed record MakePayment(string IdempotencyKey, decimal Amount) : ICommand<int>, IIdempotent;

internal sealed class MakePaymentHandler(PaymentsDb db) : IRequestHandler<MakePayment, int>
{
    public async ValueTask<int> Handle(MakePayment request, CancellationToken cancellationToken)
    {
        var payment = new Payment(request.Amount);
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken); // needed here only because the database chooses the number
        return request.Amount > 0 ? payment.Id : throw new InvalidOperationException("The amount must be positive.");
    }
}

/// <summary>Handled inside the transaction of the command. If a handler fails, there is no payment either.</summary>
public sealed record PaymentMade(decimal Amount) : IDomainEvent;

internal sealed class WriteHistory(PaymentsDb db) : INotificationHandler<PaymentMade>
{
    public ValueTask Handle(PaymentMade notification, CancellationToken cancellationToken)
    {
        db.History.Add(new HistoryLine { Text = $"Paid {notification.Amount}" });
        return default;
    }
}

/// <summary>Stored in the same commit as the payment, and handled afterwards, at least once.</summary>
[MessageName("payments.receipt-due.v1")]
public sealed record ReceiptDue(decimal Amount) : IOutboxMessage;

internal sealed class SendReceipt(Mailbox mailbox) : INotificationHandler<ReceiptDue>
{
    public ValueTask Handle(ReceiptDue notification, CancellationToken cancellationToken)
    {
        mailbox.Send($"You paid {notification.Amount}.");
        return default;
    }
}

public sealed class Payment : IHasDomainEvents
{
    private readonly List<INotification> _events = [];

    public Payment(decimal amount)
    {
        Amount = amount;
        _events.Add(new PaymentMade(amount));
        _events.Add(new ReceiptDue(amount));
    }

    public int Id { get; private set; }

    public decimal Amount { get; private set; }

    public IReadOnlyCollection<INotification> DomainEvents => _events;

    public void ClearDomainEvents() => _events.Clear();
}

public sealed class HistoryLine
{
    public int Id { get; private set; }

    public required string Text { get; init; }
}

public sealed class PaymentsDb(DbContextOptions<PaymentsDb> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<HistoryLine> History => Set<HistoryLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables();
}

/// <summary>Stands for the mail server.</summary>
public sealed class Mailbox
{
    private readonly TaskCompletionSource<string> _first = new();

    public Task<string> First => _first.Task;

    public void Send(string text) => _first.TrySetResult(text);
}

/// <summary>A web application reads the user from the request.</summary>
internal sealed class OneUser : IRequestUser
{
    public string? UserId => "ada";

    public string? GroupId => null;
}
