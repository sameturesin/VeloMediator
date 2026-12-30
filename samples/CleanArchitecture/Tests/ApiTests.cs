using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shop.Api.Controllers;
using Shop.Catalog;
using Shop.Orders.Application;
using Shop.Orders.Contracts;
using Shop.Kernel;
using VeloMediator;
using VeloMediator.Testing;

namespace Shop.Tests;

/// <summary>The whole application with a database file of its own. Messages are recorded and still reach their handlers.</summary>
public sealed class ShopApplication : WebApplicationFactory<Program>
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"shop-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
        => builder.UseSetting("ConnectionStrings:Orders", $"Data Source={_file};Pooling=False").ConfigureLogging(static l => l.ClearProviders()).ConfigureServices(static s => s.RecordMessages());

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        File.Delete(_file);
    }
}

public sealed class ApiTests(ShopApplication application) : IClassFixture<ShopApplication>
{
    private readonly HttpClient _client = application.CreateClient();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_can_be_placed_read_and_cancelled_once()
    {
        var created = await _client.PostAsJsonAsync("/orders", new PlaceOrder("keyboard", 2), Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await created.Content.ReadFromJsonAsync<int>(Token);
        Assert.Equal(new OrderDto(id, "keyboard", 2, 80m, false), await _client.GetFromJsonAsync<OrderDto>($"/orders/{id}", Token));
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync(new Uri($"/orders/{id}", UriKind.Relative), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync(new Uri($"/orders/{id}", UriKind.Relative), Token)).StatusCode);
        Assert.Contains(await _client.GetFromJsonAsync<OrderDto[]>("/orders", Token) ?? [], o => o.Id == id && o.IsCancelled);
    }

    [Fact]
    public async Task The_catalog_hears_about_an_order()
    {
        var before = await _client.GetFromJsonAsync<ProductDto>("/products/mouse", Token);
        await _client.PostAsJsonAsync("/orders", new PlaceOrder("mouse", 1), Token);
        var after = await _client.GetFromJsonAsync<ProductDto>("/products/mouse", Token);
        Assert.Equal(before!.Stock - 1, after!.Stock);
        application.Services.GetRequiredService<MessageRecorder>().ShouldHavePublished<OrderPlaced>(static o => o.Product == "mouse");
    }

    [Fact]
    public async Task An_invalid_order_is_refused_with_all_problems()
    {
        var response = await _client.PostAsJsonAsync("/orders", new PlaceOrder("", 0), Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("validation", problem.GetProperty("code").GetString());
        Assert.Equal("Choose a product.", problem.GetProperty("errors").GetProperty("Product")[0].GetString());
        Assert.Equal("Order between 1 and 100 pieces.", problem.GetProperty("errors").GetProperty("Count")[0].GetString());
    }

    [Fact]
    public async Task An_unknown_order_is_not_found()
        => Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri("/orders/12345", UriKind.Relative), Token)).StatusCode);

    [Fact]
    public async Task New_orders_arrive_live_and_a_browser_that_reconnects_misses_none()
    {
        var first = await Place("keyboard");
        var second = await Place("mouse");
        Assert.Equal(second, await NextAfter(first));
        Assert.Equal(await Place("keyboard"), await NextAfter(second));

        async Task<int> Place(string product)
            => await (await _client.PostAsJsonAsync("/orders", new PlaceOrder(product, 1), Token)).Content.ReadFromJsonAsync<int>(Token);

        async Task<int> NextAfter(int id)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/orders/live") { Headers = { { "Last-Event-ID", $"{id}" } } };
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Token);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
            await foreach (var item in SseParser.Create(await response.Content.ReadAsStreamAsync(Token)).EnumerateAsync(Token))
            {
                Assert.Equal("order", item.EventType);
                Assert.Equal(item.EventId, $"{JsonSerializer.Deserialize<OrderDto>(item.Data, JsonSerializerOptions.Web)!.Id}");
                return int.Parse(item.EventId!, System.Globalization.CultureInfo.InvariantCulture);
            }

            throw new InvalidOperationException("The stream ended.");
        }
    }

    [Fact]
    public async Task A_controller_can_be_tested_with_a_fake_mediator()
    {
        var mediator = new FakeMediator().Setup((GetProduct query) => (Result<ProductDto>)new ProductDto(query.Name, 1m, 1));
        var result = await new ProductsController(mediator).Get("pen", Token);
        Assert.Equal("pen", Assert.IsType<ProductDto>(Assert.IsType<OkObjectResult>(result.Result).Value).Name);
        mediator.ShouldHaveSent<GetProduct>(static q => q.Name == "pen");
    }
}
