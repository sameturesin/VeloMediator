# Messages of Shop.Api

Written by the build. Behaviors are listed in the order in which they run.

## Commands

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `CancelOrder` | `Result<Unit>` | `CancelOrderHandler` | LoggingBehavior<br>AuditBehavior<br>ValidationBehavior<br>CachingBehavior<br>ResilienceBehavior<br>TransactionBehavior |  |
| `PlaceOrder` | `Result<int>` | `PlaceOrderHandler` | LoggingBehavior<br>AuditBehavior<br>ValidationBehavior<br>CachingBehavior<br>ResilienceBehavior<br>TransactionBehavior | `OrderPlaced` |

## Queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `GetProduct` | `Result<ProductDto>` | `GetProductHandler` | LoggingBehavior<br>ValidationBehavior<br>CachingBehavior<br>ResilienceBehavior |  |
| `GetOrder` | `Result<OrderDto>` | `GetOrderHandler` | LoggingBehavior<br>ValidationBehavior<br>CachingBehavior<br>ResilienceBehavior |  |

## Stream queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `ExportOrders` | `OrderDto` | `ExportOrdersHandler` |  |  |
| `WatchOrders` | `OrderDto` | `WatchOrdersHandler` |  |  |

## Notifications

| Message | Handlers | Strategy | Behaviors | Publishes |
|---|---|---|---|---|
| `StockIsLow` | `NoteLowStock` | Background |  |  |
| `OrderPlaced` | `TakeFromStock` | Sequential |  | `StockIsLow` |
