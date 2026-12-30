# Streams

A stream query returns its items one by one. A report with a million rows never has to be in memory as a whole.

```csharp
public sealed record ExportOrders(int Year) : IStreamQuery<OrderRow>;

internal sealed class ExportOrdersHandler(ShopDbContext db) : IStreamQueryHandler<ExportOrders, OrderRow>
{
    public async IAsyncEnumerable<OrderRow> Handle(
        ExportOrders query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var orders = db.Orders.Where(o => o.Year == query.Year).AsNoTracking().AsAsyncEnumerable();
        await foreach (var order in orders.WithCancellation(cancellationToken))
        {
            yield return new OrderRow(order.Id, order.Total);
        }
    }
}

await foreach (var row in sender.Stream(new ExportOrders(2026), cancellationToken))
{
    await writer.WriteLineAsync($"{row.Id};{row.Total}");
}
```

- `[EnumeratorCancellation]` makes the token work in both places where a caller can pass one.
- The code of the handler starts with the first item and ends when the reader stops, also in the middle.
- The scope must live until the last item was read. In a web request it does.

## Logging and time limits

`VeloMediator.Behaviors` has versions of its behaviors for streams (logging and time limits since 1.0.0-preview.4):

```csharp
builder.Services.AddMediator(m => m
    .AddModule<ShopModule>()
    .AddBehavior(typeof(StreamLoggingBehavior<,>))
    .AddBehavior(typeof(StreamAuthorizationBehavior<,>))
    .AddBehavior(typeof(StreamFeatureBehavior<,>))
    .AddBehavior(typeof(StreamTimeoutBehavior<,>)));
```

- **`StreamLoggingBehavior`** writes one line at the end: the name, the number of items, the outcome, and the time that the **handler** needed. The time in which the reader works with the items does not count. A reader that stops early is no error.
- **`StreamTimeoutBehavior`** limits each wait for the next item to 30 seconds. So an export may take an hour, but not hang. When the limit is reached, the handler is canceled and the reader gets a `RequestFailedException` with the code `timeout`. Change it with `RequestResilienceOptions.StreamTimeout`, or for one query with `[Resilience(TimeoutSeconds = 120)]`.
- A stream is never repeated, because the reader already has items. `Retries` or `Pipeline` on a stream query is an exception.

## Live in the browser: server-sent events

A browser can receive the items of a stream while they arrive, over a normal HTTP request. ASP.NET Core 10 writes the format, so this needs no further package:

```csharp
public sealed record WatchOrders(int? AfterId) : IStreamQuery<OrderDto>; // the handler returns new orders and never ends

app.MapGet("/orders/live", (
    [FromHeader(Name = "Last-Event-ID")] int? lastId, ISender sender, HttpContext http, IHostApplicationLifetime application) =>
{
    http.Response.RegisterForDispose(application.ApplicationStopping.Register(http.Abort));
    return TypedResults.ServerSentEvents(sender.Stream(new WatchOrders(lastId), http.RequestAborted)
        .Select(o => new SseItem<OrderDto>(o, "order") { EventId = $"{o.Id}" }));
});
```

```js
const source = new EventSource("/orders/live");
source.addEventListener("order", e => show(JSON.parse(e.data)));
```

The Clean Architecture sample has all of it: the [handler](../../samples/CleanArchitecture/Orders/Application/WatchOrders.cs), the same endpoint in a [controller](../../samples/CleanArchitecture/Api/Controllers/OrdersController.cs), and the [page](../../samples/CleanArchitecture/Api/wwwroot/live.html). Start it, open `/live.html` and place an order.

- **The browser reconnects by itself** and sends the last `EventId` in the header `Last-Event-ID`. A handler that continues after it loses nothing. Without an `EventId`, everything starts again from the beginning.
- **It also reconnects when the stream has ended.** If yours has an end, send a last event with a name of its own, such as `done`, and call `source.close()` there.
- **Do not forget the line with `ApplicationStopping`.** Otherwise each open page delays the shutdown of the server until its time limit.
- A failure before the first event, such as a missing permission, is a normal response with its status, if you use [`AddMediatorProblemDetails`](aspnetcore.md). `EventSource` does not try again then. After the first event the connection breaks, and the browser reconnects.
- `StreamTimeoutBehavior` ends a stream that is silent for 30 seconds. Allow a live one more: `[Resilience(TimeoutSeconds = 86400)]`.
- `EventSource` cannot send an `Authorization` header. The sign-in must be in a cookie.
- The handler of the sample asks the database once a second for each open page. That is simple and works with several servers. For many readers, let one reader ask and share the result.
- Continuing after the highest number is safe only if numbers become visible in their order. In databases where several transactions write at the same time, a lower number can be committed later and would be missed.

For traffic in both directions, use SignalR.

## Your own behavior

A behavior sees the whole stream:

```csharp
public sealed class CountItems<TQuery, T>(ILogger<TQuery> logger) : IStreamBehavior<TQuery, T>
    where TQuery : IStreamQuery<T>
{
    public async IAsyncEnumerable<T> Handle(
        TQuery query, StreamPipeline<TQuery, T> next, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var item in next.Invoke(query, cancellationToken))
        {
            count++;
            yield return item;
        }

        logger.LogInformation("{Query} returned {Count} items", typeof(TQuery).Name, count);
    }
}
```

Next: [several projects](modules.md)
