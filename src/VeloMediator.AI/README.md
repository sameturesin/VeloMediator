# VeloMediator.AI

Offers chosen queries of [VeloMediator](https://www.nuget.org/packages/VeloMediator), a source-generated mediator for .NET, as tools for AI models. It uses Microsoft.Extensions.AI, so the model behind it does not matter.

```shell
dotnet add package VeloMediator.AI
```

```csharp
[AITool("Finds one order by its number.")]
[RequirePermission("orders.read")]                 // without a rule for the callers it does not compile
public sealed record GetOrder(int Id) : IQuery<Result<Order>>;

builder.Services.AddMediatorTools();
var options = new ChatOptions { Tools = [.. services.GetMediatorTools()] };
```

- Only queries can be tools. A command with `[AITool]` does not compile
- Each call goes through your behaviors, with the permissions of the user who talks to the model
- The same tools work in a server of the Model Context Protocol (MCP)

[Guide to the tools, with what remains your part](https://github.com/sameturesin/VeloMediator/blob/main/docs/guide/ai-tools.md)

[Sample application](https://github.com/sameturesin/VeloMediator-CleanArchitecture) ·
[Repository](https://github.com/sameturesin/VeloMediator) ·
[Changelog](https://github.com/sameturesin/VeloMediator/blob/main/CHANGELOG.md)

Apache-2.0
