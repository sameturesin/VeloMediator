# Clean Architecture sample

A small shop as a web API with controllers, EF Core and SQLite.

| Project | Content |
|---|---|
| `Api` | Controllers, and what the ready-made behaviors need to know about HTTP |
| `Orders/Domain` | The order and its rules. No reference to anything |
| `Orders/Application` | Messages and handlers, with an interface for the database |
| `Orders/Infrastructure` | EF Core. Each command runs in one transaction |
| `Orders/Contracts` | The notification that other modules may listen to |
| `Catalog` | A module that is too small for layers |
| `Kernel` | `Result` and the message interfaces of this shop |
| `Tests` | The whole API with a recorder, and a controller with a fake mediator |

Look at these first: [`PlaceOrder.cs`](Orders/Application/PlaceOrder.cs) for a complete use case, [`Program.cs`](Api/Program.cs) for the behaviors, [`Catalog.cs`](Catalog/Catalog.cs) for a cached query, [`WatchOrders.cs`](Orders/Application/WatchOrders.cs) for new orders live in the browser (open `/live.html`), and [`message-map.md`](Api/message-map.md), which the build writes.

```shell
dotnet run --project samples/CleanArchitecture/Api
dotnet test --project samples/CleanArchitecture/Tests
```
