# VMED038: Stored messages cannot be read any more

An outbox holds messages that an older version of your application has written. After this change they could not be read, or a value in them would be lost without a sign. The check compares your classes with `stored-messages.txt`, a file beside the project. Without the file there is no check; see [the guide](../guide/efcore.md#names-and-versions).

```csharp
[MessageName("orders.receipt-due.v1")]
public sealed record ReceiptDue(int OrderId, string Email) : IOutboxMessage; // VMED038: Email is new, and old messages have no value for it
```

## How to fix it

Give the new property a meaning for old messages, with `string?` or a default value:

```csharp
public sealed record ReceiptDue(int OrderId, string? Email = null) : IOutboxMessage;
```

Or add a class with the next version of the name, and keep the old one with its handler until no old message is left:

```csharp
[MessageName("orders.receipt-due.v2")]
public sealed record ReceiptDueV2(int OrderId, string Email) : IOutboxMessage;
```

If no such message was ever stored, for example because the class was not released yet, delete its lines in `stored-messages.txt` and record it again.
