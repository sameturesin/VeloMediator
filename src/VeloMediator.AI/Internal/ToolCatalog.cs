using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.AI.Internal;

/// <summary>The tools of an application. They are described once, when they are first asked for.</summary>
internal sealed class ToolCatalog
{
    private readonly IServiceProvider _root;
    private readonly Tool[] _tools;

    public ToolCatalog(IServiceProvider root, IQueryCatalog catalog, AIToolOptions options)
    {
        _root = root;

        // Only what can be set is an argument. A computed property such as a cache key is none.
        var responses = options.SerializerOptions;
        var arguments = new JsonSerializerOptions(responses);
        arguments.TypeInfoResolver = (arguments.TypeInfoResolver ?? throw new InvalidOperationException("The serializer options of the tools have no TypeInfoResolver.")).WithAddedModifier(RemoveComputed);

        var tools = new SortedDictionary<string, Tool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (query, response) in catalog.Queries)
        {
            if (query.GetCustomAttribute<AIToolAttribute>() is not { } attribute)
            {
                continue;
            }

            // The build reports this too, but not in a project that does not see the analyzer.
            if (!query.IsDefined(typeof(RequirePermissionAttribute), inherit: true) && !query.IsDefined(typeof(AllowEveryoneAttribute), inherit: false))
            {
                throw new InvalidOperationException($"An AI model can call '{query}', but nothing says who may see its answer. Add [RequirePermission(...)], or [AllowEveryone] if everybody may.");
            }

            var name = attribute.Name ?? query.Name;
            if (name.Length is 0 or > 64 || !name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                throw new InvalidOperationException($"'{name}' cannot be the name of a tool. Set the Name of the [AITool] of '{query}' to 1 to 64 letters, digits, '_' or '-'.");
            }

            if (!tools.TryAdd(name, new(name, attribute.Description, arguments.GetTypeInfo(query), responses.GetTypeInfo(response), options.SelectResponse)))
            {
                throw new InvalidOperationException($"'{tools[name].Arguments.Type}' and '{query}' are both the tool '{name}'. Set the Name of one [AITool].");
            }
        }

        _tools = [.. tools.Values];
    }

    public IReadOnlyList<AIFunction> ToolsFor(IServiceProvider services)
    {
        // The IServiceProvider that a scope resolves is the scope itself, whatever wrapper was used to ask for it.
        var provider = services.GetRequiredService<IServiceProvider>();
        var scope = ReferenceEquals(provider, _root) ? null : provider;
        return Array.ConvertAll(_tools, t => new QueryFunction(t, scope));
    }

    private static void RemoveComputed(JsonTypeInfo type)
    {
        for (var i = type.Kind == JsonTypeInfoKind.Object ? type.Properties.Count - 1 : -1; i >= 0; i--)
        {
            if (type.Properties[i] is { Set: null, AssociatedParameter: null, IsExtensionData: false })
            {
                type.Properties.RemoveAt(i);
            }
        }
    }
}

/// <summary>What is the same for every scope.</summary>
internal sealed class Tool(string name, string description, JsonTypeInfo arguments, JsonTypeInfo response, Func<object, object?>? select)
{
    public string Name => name;

    public string Description => description;

    public JsonTypeInfo Arguments => arguments;

    public JsonTypeInfo Response => response;

    public Func<object, object?>? Select => select;

    public JsonElement Schema { get; } = AIJsonUtilities.CreateJsonSchema(arguments.Type, serializerOptions: arguments.Options);
}
