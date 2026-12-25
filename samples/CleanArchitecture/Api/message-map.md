# Messages of Shop.Api

Written by the build. Behaviors are listed in the order in which they run.

## Commands

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `CancelOrder` | `Result<Unit>` | `CancelOrderHandler` | LoggingBehavior<br>ValidationBehavior |  |
| `PlaceOrder` | `Result<int>` | `PlaceOrderHandler` | LoggingBehavior<br>ValidationBehavior | `OrderPlaced` |

## Queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `GetProduct` | `Result<ProductDto>` | `GetProductHandler` | LoggingBehavior<br>ValidationBehavior |  |
| `GetOrder` | `Result<OrderDto>` | `GetOrderHandler` | LoggingBehavior<br>ValidationBehavior |  |

## Stream queries

| Message | Response | Handler | Behaviors | Publishes |
|---|---|---|---|---|
| `ExportOrders` | `OrderDto` | `ExportOrdersHandler` |  |  |

## Notifications

| Message | Handlers | Strategy | Behaviors | Publishes |
|---|---|---|---|---|
| `StockIsLow` | `NoteLowStock` | Background |  |  |
| `OrderPlaced` | `TakeFromStock` | Sequential |  | `StockIsLow` |
