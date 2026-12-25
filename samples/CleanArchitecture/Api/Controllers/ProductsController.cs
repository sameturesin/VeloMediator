using Microsoft.AspNetCore.Mvc;
using Shop.Catalog;
using VeloMediator;
using VeloMediator.AspNetCore;

namespace Shop.Api.Controllers;

[ApiController]
[Route("products")]
public sealed class ProductsController(ISender sender) : ControllerBase
{
    [HttpGet("{name}")]
    public async Task<ActionResult<ProductDto>> Get(string name, CancellationToken cancellationToken)
        => (await sender.Send(new GetProduct(name), cancellationToken)).ToActionResult(r => Ok(r.Value));
}
