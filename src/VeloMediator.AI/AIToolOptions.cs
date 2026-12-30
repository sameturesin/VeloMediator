using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace VeloMediator.AI;

/// <summary>Settings of the tools.</summary>
public sealed class AIToolOptions
{
    /// <summary>
    /// How arguments are read and responses are written. The default is strict: an unknown, a repeated or a missing argument is refused.
    /// With native AOT, insert your <see cref="JsonSerializerContext"/> into the <see cref="JsonSerializerOptions.TypeInfoResolverChain"/>.
    /// </summary>
    public JsonSerializerOptions SerializerOptions { get; } = new(AIJsonUtilities.DefaultOptions)
    {
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false,
    };

    /// <summary>
    /// Takes out of a successful response what the model should see, for example the value of your result type. Without it the whole
    /// response is written.
    /// </summary>
    public Func<object, object?>? SelectResponse { get; set; }
}
