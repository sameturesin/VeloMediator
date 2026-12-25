# Messages of ModularSample.App

Written by the build. Behaviors are listed in the order in which they run.

## Commands

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `SendInvoice` | `Result<string>` | `SendInvoiceHandler` | LogBehavior<br>AuditBehavior |  |
| `CloseDay` | `Result<decimal>` | `CloseDayHandler` | LogBehavior<br>AuditBehavior |  |
| `PlaceOrder` | `Result<int>` | `PlaceOrderHandler` | LogBehavior<br>AuditBehavior<br>ValidationBehavior | `OrderPlaced` |

## Queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `GetPrice` | `Result<decimal>` | `GetPriceHandler` | LogBehavior |  |

## Stream queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `ListPrices` | `PricedProduct` | `ListPricesHandler` | CountItemsBehavior |  |

## Notifications

| Message | Handlers | Strategy | Behaviors | Publishes |
|---|---|---|---|---|
| `OrderPlaced` | `NoteOpenAmount` | Sequential | LogNotificationBehavior |  |
