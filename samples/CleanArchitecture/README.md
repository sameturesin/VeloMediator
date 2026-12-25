# Clean Architecture sample

A small shop as a web API with controllers, EF Core and SQLite.

| Project | Content |
|---|---|
| `Api` | Controllers, and the one place that turns a failure into an HTTP answer |
| `Orders/Domain` | The order and its rules. No reference to anything |
| `Orders/Application` | Messages and handlers, with an interface for the database |
| `Orders/Infrastructure` | EF Core |
| `Orders/Contracts` | The notification that other modules may listen to |
| `Catalog` | A module that is too small for layers |
| `Kernel` | `Result`, the message interfaces of this shop, logging and validation behaviors |
| `Tests` | The whole API with a recorder, and a controller with a fake mediator |

Look at these first: [`PlaceOrder.cs`](Orders/Application/PlaceOrder.cs) for a complete use case, [`Behaviors.cs`](Kernel/Behaviors.cs) for validation without exceptions, and [`message-map.md`](Api/message-map.md), which the build writes.

```shell
dotnet run --project samples/CleanArchitecture/Api
dotnet test --project samples/CleanArchitecture/Tests
```
