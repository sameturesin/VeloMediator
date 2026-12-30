# VMED039: Form of a stored message is not recorded

An outbox message is new, or it was changed in a way that old messages can follow, and `stored-messages.txt` does not know it yet. Without the present form in the file, a later change could not be checked.

```csharp
[MessageName("orders.receipt-due.v1")]
public sealed record ReceiptDue(int OrderId, string? Note = null) : IOutboxMessage; // VMED039: Note is not in the file
```

## How to fix it

```shell
dotnet build -p:VeloMediatorUpdateStoredMessages=true
```

Commit the file. In a review, its difference shows exactly what changes for stored messages.

A project without `stored-messages.txt` is not checked, so this warning never appears there.
