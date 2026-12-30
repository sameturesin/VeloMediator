#if NET11_0_OR_GREATER
using System.IO.Pipelines;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace VeloMediator.AI.Tests;

public sealed class ModelContextProtocolTests
{
    [Fact]
    public async Task A_server_of_the_protocol_offers_the_tools_and_makes_a_scope_for_each_call()
    {
        var token = TestContext.Current.CancellationToken;
        await using var provider = App.Create();
        var (toServer, toClient) = (new Pipe(), new Pipe());
        McpServerPrimitiveCollection<McpServerTool> tools = [.. provider.GetMediatorTools().Select(static t => McpServerTool.Create(t))];
        await using var server = McpServer.Create(new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), new() { ToolCollection = tools }, serviceProvider: provider);
        var running = server.RunAsync(token);
        await using (var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: token))
        {
            Assert.Equal(["Broken", "CountOrders", "Picky", "find_order"], (await client.ListToolsAsync(cancellationToken: token)).Select(static t => t.Name).Order(StringComparer.Ordinal));
            Assert.Equal("4", await Call("Picky", new() { ["size"] = 4 }));

            // Nobody is signed in in the new scope, and the query says so.
            Assert.Contains("unauthorized", await Call("find_order", new() { ["orderId"] = 7 }), StringComparison.Ordinal);
            Assert.DoesNotContain("secret", await Call("Broken", new() { ["expected"] = false }), StringComparison.Ordinal);

            async Task<string> Call(string name, Dictionary<string, object?> arguments)
                => Assert.IsType<TextContentBlock>(Assert.Single((await client.CallToolAsync(name, arguments, cancellationToken: token)).Content)).Text;
        }

        await toServer.Writer.CompleteAsync();
        await running;
    }
}
#endif
