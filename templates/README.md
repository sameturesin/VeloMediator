# VeloMediator.Templates

Item templates for [VeloMediator](https://github.com/sameturesin/VeloMediator), a source-generated mediator for .NET.

```bash
dotnet new install VeloMediator.Templates

dotnet new velo-module -n OrdersModule
dotnet new velo-command -n PlaceOrder --response int
dotnet new velo-query -n GetOrder --response "Order?"
dotnet new velo-notification -n OrderPlaced --strategy Parallel
```

Each command writes one file with the message and its handler into the current project and uses its root namespace.

[A sample application that uses every VeloMediator package](https://github.com/sameturesin/VeloMediator-CleanArchitecture)
