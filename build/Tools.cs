// Used by check-package.sh: a model, here a class that always asks for order 7, calls a query. Also runs as a native AOT program.
using System.ComponentModel;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using VeloMediator;
using VeloMediator.AI;
using VeloMediator.Behaviors;

var services = new ServiceCollection();
services.AddMediator(m => m.AddModule<ToolsModule>().AddBehavior(typeof(AuthorizationBehavior<,>)));
services.AddMediatorTools(o =>
{
    o.SerializerOptions.TypeInfoResolverChain.Insert(0, ToolsJson.Default);
    o.SelectResponse = r => r is Result<Order> result ? result.Value : r;
});
services.AddSingleton<IPermissionChecker, Everything>();
services.AddChatClient(new Model()).UseFunctionInvocation();
await using var provider = services.BuildServiceProvider(validateScopes: true);
await using var scope = provider.CreateAsyncScope();

var options = new ChatOptions { Tools = [.. scope.ServiceProvider.GetMediatorTools()] };
Console.WriteLine((await scope.ServiceProvider.GetRequiredService<IChatClient>().GetResponseAsync("Where is my order?", options)).Text);

[MediatorModule]
public sealed partial class ToolsModule;

[AITool("Finds one order of the user by its number.")]
[RequirePermission("orders.read")]
public sealed record GetOrder([property: Description("The number of the order, for example 1042.")] int Id) : IQuery<Result<Order>>;

public sealed record Order(int Id, string Product);

public sealed record Result<T>(T? Value, Failure? Failure) : IFailureResult<Result<T>>, IHasFailure
{
    public static Result<T> FromFailure(Failure failure) => new(default, failure);
}

internal sealed class GetOrderHandler : IRequestHandler<GetOrder, Result<Order>>
{
    public ValueTask<Result<Order>> Handle(GetOrder request, CancellationToken cancellationToken) => new(new Result<Order>(new(request.Id, "keyboard"), null));
}

internal sealed class Everything : IPermissionChecker
{
    public ValueTask<PermissionResult> Check(string permission, object request, CancellationToken cancellationToken) => new(PermissionResult.Granted);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GetOrder))]
[JsonSerializable(typeof(Result<Order>))]
internal sealed partial class ToolsJson : JsonSerializerContext;

internal sealed class Model : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => Task.FromResult(new ChatResponse(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().FirstOrDefault() is { } result
            ? new ChatMessage(ChatRole.Assistant, result.Result?.ToString())
            : new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("1", options!.Tools!.Single().Name, new Dictionary<string, object?> { ["id"] = 7 })])));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
