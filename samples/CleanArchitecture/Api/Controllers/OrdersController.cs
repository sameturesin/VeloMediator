using System.Net.ServerSentEvents;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Shop.Orders.Application;
using VeloMediator;
using VeloMediator.AspNetCore;

namespace Shop.Api.Controllers;

/// <summary>Translates between HTTP and messages, and does nothing else.</summary>
[ApiController]
[Route("orders")]
public sealed class OrdersController(ISender sender) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<int>> Place(PlaceOrder command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Failure is null ? CreatedAtAction(nameof(Get), new { id = result.Value }, result.Value) : result.Failure.ToActionResult();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderDto>> Get(int id, CancellationToken cancellationToken)
        => (await sender.Send(new GetOrder(id), cancellationToken)).ToActionResult(r => Ok(r.Value));

    [HttpDelete("{id:int}")]
    public async Task<ActionResult> Cancel(int id, CancellationToken cancellationToken)
        => (await sender.Send(new CancelOrder(id), cancellationToken)).ToActionResult(_ => NoContent());

    /// <summary>ASP.NET Core writes the items while they arrive from the database.</summary>
    [HttpGet]
    public IAsyncEnumerable<OrderDto> Export(CancellationToken cancellationToken) => sender.Stream(new ExportOrders(), cancellationToken);

    /// <summary>New orders as server-sent events. A browser that reconnects names the last one it has seen. The page is wwwroot/live.html.</summary>
    [HttpGet("live")]
    public ServerSentEventsResult<OrderDto> Live(
        [FromHeader(Name = "Last-Event-ID")] int? lastEventId, [FromServices] IHostApplicationLifetime application, CancellationToken cancellationToken)
    {
        // Without this, an open page would delay the shutdown of the server until its time limit.
        Response.RegisterForDispose(application.ApplicationStopping.Register(HttpContext.Abort));
        return TypedResults.ServerSentEvents(sender.Stream(new WatchOrders(lastEventId), cancellationToken)
            .Select(static o => new SseItem<OrderDto>(o, "order") { EventId = $"{o.Id}" }));
    }
}
