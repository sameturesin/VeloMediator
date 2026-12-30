# VMED040: Stored message has no class any more

`stored-messages.txt` contains a message name that no class of this project has. If the outbox still holds such messages, they cannot be delivered. They are tried again and in the end given up.

```text
orders.receipt-due.v1      VMED040, because ReceiptDue was deleted or has another [MessageName]
  OrderId: int
```

## How to fix it

- The name was changed by accident: take it back. The name of the class may change, the one in `[MessageName]` may not.
- The message is not needed any more: keep the class and its handler until no server stores it and the outbox has none left. Then delete the class and its lines in the file.
