# VeloMediator.EntityFrameworkCore

EF Core behaviors for [VeloMediator](https://www.nuget.org/packages/VeloMediator), a source-generated mediator for .NET: one transaction for each command, domain events, a transactional outbox and inbox, idempotent commands and recurring commands.

```shell
dotnet add package VeloMediator.EntityFrameworkCore
```

```csharp
builder.Services.AddMediatorDatabase<ShopDb>();
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(TransactionBehavior<,>))     // commit on success, take back on failure
    .AddBehavior(typeof(IdempotencyBehavior<,>)));   // the second click gets the first answer

public sealed record PlaceOrder(string IdempotencyKey, string Product) : ICommand<Result<int>>, IIdempotent;

public sealed record OrderPlaced(string Product) : IDomainEvent;       // handled inside the transaction

[MessageName("orders.receipt-due.v1")]
public sealed record ReceiptDue(Guid OrderId) : IOutboxMessage;        // stored, then delivered after the commit
```

The outbox and idempotency need a few tables. Add this line and a migration:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddMediatorTables();
```

- Messages are delivered **at least once**. Several servers share the work, and failed handlers are repeated with growing pauses
- Messages can wait until a time, be canceled, and be delivered in order for each key
- Transactions and domain events work with every relational provider. Outbox, inbox and idempotency need SQL Server or PostgreSQL

[Guide for EF Core](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/efcore.md)

[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Repository](https://github.com/sameturesin/VeloMediator) ·
[Changelog](https://github.com/sameturesin/VeloMediator/blob/main/CHANGELOG.md)

Apache-2.0
