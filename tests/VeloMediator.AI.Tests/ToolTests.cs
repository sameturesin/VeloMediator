using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator.Behaviors;

namespace VeloMediator.AI.Tests;

public sealed class ToolTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AIFunctionArguments Arguments(string json) => new(JsonSerializer.Deserialize<Dictionary<string, object?>>(json));

    private static async Task<string> Call(string tool, string arguments, string? user = "ayse", Action<AIToolOptions>? configure = null)
    {
        await using var provider = App.Create(configure);
        await using var scope = provider.ScopeOf(user);
        return await Call(scope.ServiceProvider.GetMediatorTools(), tool, Arguments(arguments));
    }

    private static async Task<string> Call(IEnumerable<AIFunction> tools, string tool, AIFunctionArguments arguments)
        => Assert.IsType<JsonElement>(await tools.Single(t => t.Name == tool).InvokeAsync(arguments, Token)).GetRawText();

    [Fact]
    public async Task Only_marked_queries_are_offered()
    {
        await using var provider = App.Create();
        var tools = provider.GetMediatorTools();
        Assert.Equal(["Broken", "CountOrders", "find_order", "Picky"], tools.Select(static t => t.Name));
        Assert.Equal("Finds one order by its number.", tools.Single(static t => t.Name == "find_order").Description);
    }

    [Fact]
    public async Task The_schema_describes_what_can_be_set()
    {
        await using var provider = App.Create();
        var tools = provider.GetMediatorTools().ToDictionary(static t => t.Name, static t => JsonNode.Parse(t.JsonSchema.GetRawText())!);
        var find = tools["find_order"];
        Assert.Equal("object", (string?)find["type"]);
        Assert.Equal(["orderId"], find["properties"]!.AsObject().Select(static p => p.Key)); // not cacheKey
        Assert.Equal("The number of the order.", (string?)find["properties"]!["orderId"]!["description"]);
        Assert.Equal("integer", (string?)find["properties"]!["orderId"]!["type"]);
        Assert.Equal(["orderId"], find["required"]!.AsArray().Select(static n => (string?)n));
        Assert.False((bool?)find["additionalProperties"]);

        var count = tools["CountOrders"];
        Assert.Equal(["period"], count["required"]!.AsArray().Select(static n => (string?)n));
        Assert.Equal(["Newest", "Oldest"], count["properties"]!["sort"]!["enum"]!.AsArray().Select(static n => (string?)n));
        Assert.Equal(["size"], tools["Picky"]["properties"]!.AsObject().Select(static p => p.Key));
    }

    [Fact]
    public async Task A_call_runs_the_query_and_writes_the_chosen_part_of_the_response()
    {
        Assert.Equal("""{"id":7,"product":"keyboard","user":"ayse"}""", await Call("find_order", """{"orderId":7}"""));
        Assert.Contains("""{"value":{"id":7""", await Call("find_order", """{"orderId":7}""", configure: static _ => { }), StringComparison.Ordinal);
        Assert.Equal("null", await Call("find_order", """{"orderId":7}""", configure: static o => o.SelectResponse = static _ => null));
    }

    [Fact]
    public async Task Arguments_of_every_form_are_read()
    {
        Assert.Equal("3", await Call("CountOrders", """{"period":{"from":"2026-01-02"},"sort":"Oldest"}"""));
        Assert.Equal(new(new(new(2026, 1, 2)), Sort.Oldest), Handlers.LastCount);

        await using var provider = App.Create();
        await using var scope = provider.ScopeOf("ayse");
        Assert.Equal("3", await Call(scope.ServiceProvider.GetMediatorTools(), "CountOrders", new() { ["period"] = new Period(new(2026, 1, 3)), ["product"] = "pen", ["sort"] = JsonValue.Create("Newest") }));
        Assert.Equal(new(new(new(2026, 1, 3)), Sort.Newest, "pen"), Handlers.LastCount);
    }

    [Theory]
    [InlineData("find_order", """{}""", "Missing: 'orderId'.")]
    [InlineData("find_order", """{"orderId":"7"}""", "The value at '$.orderId' does not fit the schema.")]
    [InlineData("find_order", """{"orderId":null}""", "The value at '$.orderId' does not fit the schema.")]
    [InlineData("find_order", """{"orderId":7,"cacheKey":"x"}""", "There is no argument 'cacheKey'.")]
    [InlineData("find_order", """{"orderId":7,"all":true}""", "There is no argument 'all'.")]
    [InlineData("CountOrders", """{"period":null}""", "does not fit the schema.")]
    [InlineData("CountOrders", """{"period":{"from":"2026-01-02","x":1}}""", "does not fit the schema.")]
    [InlineData("CountOrders", """{"period":{}}""", "does not fit the schema.")]
    [InlineData("Picky", """{"size":0}""", "A value is not valid.")]
    public async Task Wrong_arguments_are_explained_without_names_of_classes(string tool, string arguments, string expected)
    {
        var error = JsonNode.Parse(await Call(tool, arguments))!["error"]!;
        Assert.Equal("invalid_arguments", (string?)error["code"]);
        Assert.EndsWith(expected, (string?)error["message"], StringComparison.Ordinal);
        Assert.DoesNotContain("VeloMediator", (string?)error["message"], StringComparison.Ordinal);
        Assert.DoesNotContain("secret", (string?)error["message"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "unauthorized")]
    [InlineData("guest", "forbidden")]
    public async Task The_permissions_of_the_user_count(string? user, string code)
        => Assert.Equal(code, (string?)JsonNode.Parse(await Call("find_order", """{"orderId":7}""", user))!["error"]!["code"]);

    [Fact]
    public async Task A_failure_is_an_answer_and_an_exception_is_not()
    {
        Assert.Equal(
            """{"error":{"code":"orders.not-found","message":"There is no such order.","details":[{"member":"OrderId","code":"unknown","message":"Not known."}]}}""",
            await Call("find_order", """{"orderId":404}"""));
        Assert.Equal("""{"error":{"code":"down","message":"Try later."}}""", await Call("Broken", """{"expected":true}"""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("Broken", """{"expected":false}"""));
    }

    [Fact]
    public async Task Tools_of_a_scope_stay_in_it_and_those_of_the_root_use_the_scope_of_the_call()
    {
        await using var provider = App.Create();
        await using var first = provider.ScopeOf("first");
        await using var second = provider.ScopeOf("second");
        Assert.Contains("first", await Call(first.ServiceProvider.GetMediatorTools(), "find_order", new() { ["orderId"] = 1, Services = second.ServiceProvider }), StringComparison.Ordinal);
        Assert.Contains("first", await Call(first.ServiceProvider.GetMediatorTools(), "find_order", new() { ["orderId"] = 1, Services = provider }), StringComparison.Ordinal);
        Assert.Contains("second", await Call(provider.GetMediatorTools(), "find_order", new() { ["orderId"] = 1, Services = second.ServiceProvider }), StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(provider.GetMediatorTools(), "find_order", new() { ["orderId"] = 1 }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(provider.GetMediatorTools(), "find_order", new() { ["orderId"] = 1, Services = provider }));
    }

    [Fact]
    public async Task A_cancellation_reaches_the_handler()
    {
        await using var provider = App.Create();
        await using var scope = provider.ScopeOf("ayse");
        var tool = scope.ServiceProvider.GetMediatorTools().Single(static t => t.Name == "CountOrders");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await tool.InvokeAsync(Arguments("""{"period":{"from":"2026-01-02"}}"""), new CancellationToken(true)));
    }

    [Fact]
    public async Task The_client_of_Microsoft_Extensions_AI_calls_the_tools()
    {
        await using var provider = App.Create();
        await using var scope = provider.ScopeOf("ayse");
        using var model = new Model();
        using var client = new ChatClientBuilder(model).UseFunctionInvocation().Build(provider); // the root provider, as a singleton client has it
        var answer = await client.GetResponseAsync("Where is order 7?", new() { Tools = [.. scope.ServiceProvider.GetMediatorTools()] }, Token);
        Assert.Contains("keyboard", answer.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(OpenQueries), "nothing says who may see its answer")]
    [InlineData(typeof(BadName), "cannot be the name of a tool")]
    [InlineData(typeof(SameName), "are both the tool 'Find_Order'")]
    public void Wrong_tools_are_refused(Type catalog, string message)
    {
        using var provider = new ServiceCollection().AddMediatorTools().AddSingleton(typeof(IQueryCatalog), catalog).BuildServiceProvider();
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(provider.GetMediatorTools).Message, StringComparison.Ordinal);
    }

    internal abstract class Catalog(params Type[] queries) : IQueryCatalog
    {
        public IReadOnlyDictionary<Type, Type> Queries { get; } = queries.ToDictionary(static q => q, static _ => typeof(int));
    }

    // Abstract, so that the build does not refuse them first.
    [AITool("Open.")]
    private abstract class Open : IQuery<int>;

    [AITool("Name.", Name = "find order"), AllowEveryone]
    private abstract class Bad : IQuery<int>;

    [AITool("Same.", Name = "Find_Order"), AllowEveryone]
    private abstract class Same : IQuery<int>;

    internal sealed class OpenQueries() : Catalog(typeof(Open));

    internal sealed class BadName() : Catalog(typeof(Bad));

    internal sealed class SameName() : Catalog(typeof(FindOrder), typeof(Same));

    /// <summary>A model that asks for order 7 and then repeats what the tool said.</summary>
    private sealed class Model : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var result = messages.SelectMany(static m => m.Contents).OfType<FunctionResultContent>().FirstOrDefault();
            return Task.FromResult(new ChatResponse(result is null
                ? new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("1", "find_order", new Dictionary<string, object?> { ["orderId"] = 7 })])
                : new ChatMessage(ChatRole.Assistant, result.Result?.ToString())));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
