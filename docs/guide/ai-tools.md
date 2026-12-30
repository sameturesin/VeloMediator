# Tools for AI models

After 1.0.0-preview.3. A model in your application can answer "where is my order?" only if it can ask your application. Offer it the queries that you choose:

```shell
dotnet add package VeloMediator.AI --prerelease
```

```csharp
[AITool("Finds one order of the user by its number.")]
[RequirePermission("orders.read")]
public sealed record GetOrder([property: Description("The number of the order, for example 1042.")] int Id) : IQuery<Result<Order>>;

builder.Services.AddMediatorTools();
```

Then give the tools to a chat client of [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai). Which model is behind it does not matter:

```csharp
app.MapPost("/chat", async (string question, IChatClient client, IServiceProvider services, CancellationToken ct) =>
{
    var options = new ChatOptions { Tools = [.. services.GetMediatorTools()] };
    return (await client.GetResponseAsync(question, options, ct)).Text;
});

builder.Services.AddChatClient(yourClient).UseFunctionInvocation(); // runs the tools that the model asks for
```

The text in `[AITool]` is written for the model: what the query answers, and when to use it. `[Description]` from `System.ComponentModel` explains a property. The name of the tool is the name of the class, or `Name`.

## What a model can do, and what not

A model is a caller that can be talked into things. A mail or a web page that it reads may contain instructions. So:

- **Only queries.** A command with `[AITool]` does not compile ([VMED041](../diagnostics/VMED041.md)).
- **Only what you marked**, and only with `[RequirePermission]` or `[AllowEveryone]` ([VMED042](../diagnostics/VMED042.md)).
- **Only what the user may do.** Each call goes through all behaviors in the scope of the request, so `AuthorizationBehavior` checks the user who is chatting. Logging, caching and time limits work as always.

What remains your part:

- **Do not take the user from the message.** The model fills every property. `GetOrders(int UserId)` lets it ask for somebody else. Take the user from `IRequestUser`, or compare in the permission checker.
- **The answer goes to the provider of the model.** Return a small type for this purpose, not the entity.
- **Limit long lists.** A thousand rows fill the memory of the model and cost money. Use a page size with a maximum.

## What the model gets

The response as JSON. If you use a result type, take the value out of it once, for all tools:

```csharp
builder.Services.AddMediatorTools(o => o.SelectResponse = response => response is IResult r ? r.Value : response); // IResult: your own interface
```

A failure is an answer too, so the model can explain it or try something else:

```json
{"error":{"code":"orders.not-found","message":"There is no such order."}}
```

The same happens with wrong arguments, code `invalid_arguments`. Arguments are read strictly: an unknown or a missing one is refused. **The message of a `Failure` reaches the model**, as it reaches a client over HTTP. An exception does not: the chat client answers with a general text and logs it.

## In a server of the Model Context Protocol

The tools also work in the [C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) of the protocol. Its server makes a scope for each call, so take them from the root provider:

```csharp
builder.Services.AddOptions<McpServerOptions>().Configure<IServiceProvider>((options, services) =>
    options.ToolCollection = [.. services.GetMediatorTools().Select(tool => McpServerTool.Create(tool))]);
```

Who is signed in there is decided by the authentication of the server. Without one, only tools with `[AllowEveryone]` answer.

## Native AOT

Name your messages and responses in a JSON context:

```csharp
builder.Services.AddMediatorTools(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ToolsJson.Default));

[JsonSerializable(typeof(GetOrder))]
[JsonSerializable(typeof(Result<Order>))]
internal sealed partial class ToolsJson : JsonSerializerContext;
```

## Testing

A tool is a function that you can call without a model:

```csharp
var tool = scope.ServiceProvider.GetMediatorTools().Single(t => t.Name == "GetOrder");
var answer = await tool.InvokeAsync(new() { ["id"] = 7 });
```

Whether a model picks the right tool depends on the model and on your descriptions. Try that with the real one.

Next: [common mistakes](common-mistakes.md)
