using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.AI.Internal;

/// <summary>
/// One query as a tool. What the model can correct or explain (wrong arguments, a refused or failed query) is an answer. Any other
/// exception is thrown, and the caller decides what the model gets to know about it.
/// </summary>
internal sealed class QueryFunction(Tool tool, IServiceProvider? scope) : AIFunction
{
    public override string Name => tool.Name;

    public override string Description => tool.Description;

    public override JsonElement JsonSchema => tool.Schema;

    public override JsonSerializerOptions JsonSerializerOptions => tool.Response.Options;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        // The own scope comes first: a chat client that lives as long as the application passes the root provider.
        var services = scope ?? arguments.Services ?? throw new InvalidOperationException(
            $"The tool '{Name}' has no scope to run in. Call GetMediatorTools on the provider of a scope, or set AIFunctionArguments.Services.");
        if (!TryRead(arguments, out var query, out var problem))
        {
            return Error("invalid_arguments", problem);
        }

        try
        {
            var response = await services.GetRequiredService<ISender>().Send(query, cancellationToken).ConfigureAwait(false);
            return response is IHasFailure { Failure: { } failure } ? Error(failure) : Write(response);
        }
        catch (RequestFailedException e)
        {
            return Error(e.Failure);
        }
    }

    private bool TryRead(AIFunctionArguments arguments, out object query, out string problem)
    {
        (query, problem) = (null!, "");
        var json = new JsonObject();
        foreach (var (name, value) in arguments)
        {
            json[name] = value switch
            {
                null => null,
                JsonNode node => node.DeepClone(),
                JsonElement element => JsonSerializer.SerializeToNode(element, ToolJson.Default.JsonElement),
                _ => JsonSerializer.SerializeToNode(value, tool.Response.Options.GetTypeInfo(value.GetType())),
            };
        }

        var known = tool.Arguments.Properties;
        if (json.Select(static p => p.Key).FirstOrDefault(name => !known.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) is { } unknown)
        {
            problem = $"There is no argument '{unknown}'.";
            return false;
        }

        var missing = known.Where(p => p.IsRequired && !json.Any(a => string.Equals(p.Name, a.Key, StringComparison.OrdinalIgnoreCase))).Select(static p => $"'{p.Name}'").ToArray();
        if (missing.Length > 0)
        {
            problem = $"Missing: {string.Join(", ", missing)}.";
            return false;
        }

        try
        {
            query = json.Deserialize(tool.Arguments)!;
            return true;
        }
        catch (JsonException e)
        {
            // The text of the exception names classes of the application, the path only names arguments.
            problem = $"The value at '{e.Path ?? "$"}' does not fit the schema.";
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            problem = "A value is not valid."; // The constructor of the query refused it.
        }

        return false;
    }

    private JsonElement Write(object? response)
    {
        if (response is null || tool.Select is not { } select)
        {
            return JsonSerializer.SerializeToElement(response, tool.Response);
        }

        return select(response) is { } selected
            ? JsonSerializer.SerializeToElement(selected, tool.Response.Options.GetTypeInfo(selected.GetType()))
            : JsonSerializer.SerializeToElement(null, tool.Response.Options.GetTypeInfo(typeof(object)));
    }

    private static JsonElement Error(Failure failure)
        => Error(failure.Code, failure.Message, failure.Details?.Select(static d => new ToolErrorDetail(d.Member, d.Code, d.Message)).ToArray());

    private static JsonElement Error(string code, string message, ToolErrorDetail[]? details = null)
        => JsonSerializer.SerializeToElement(new(new(code, message, details)), ToolJson.Default.ToolFailure);
}

internal sealed record ToolFailure(ToolError Error);

internal sealed record ToolError(string Code, string Message, ToolErrorDetail[]? Details);

internal sealed record ToolErrorDetail(string? Member, string Code, string Message);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ToolFailure))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class ToolJson : JsonSerializerContext;
