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
}
