using System.Collections.Frozen;
using System.Reflection;
using VeloMediator.Internal;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>
/// The stored names and their types. A name from the database is only ever looked up here, so nobody who can write to the table can
/// make the application load a type of their choice (CWE-502).
/// </summary>
internal sealed class MessageTypes
{
    private readonly FrozenDictionary<string, Type> _types;

    public MessageTypes(INotificationCatalog catalog)
    {
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in catalog.Notifications.Where(static t => typeof(IOutboxMessage).IsAssignableFrom(t)))
        {
            if (!types.TryAdd(NameOf(type), type))
            {
                throw new InvalidOperationException($"'{types[NameOf(type)]}' and '{type}' have the same message name '{NameOf(type)}'. A name belongs to one type.{(type.IsGenericType ? " For a generic message, derive a class with a name of its own for each type argument." : "")}");
            }
        }

        _types = types.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public Type? Find(string name) => _types.GetValueOrDefault(name);

    public static string NameOf(Type message) => message.GetCustomAttribute<MessageNameAttribute>()?.Name switch
    {
        null => throw new InvalidOperationException($"'{message}' is stored, so it needs a permanent name: [MessageName(\"orders.order-placed.v1\")]."),
        var name when string.IsNullOrWhiteSpace(name) || name.Length > 200 => throw new InvalidOperationException($"The message name of '{message}' must have 1 to 200 characters."),
        var name => name,
    };
}

internal static class InboxHandler
{
    public const int MaxLength = 400;

    public static string NameOf(Type handler)
        => TypeNames.Full(handler) is { Length: <= MaxLength } name ? name : throw new InvalidOperationException($"The full name of '{handler.Name}' is longer than {MaxLength} characters.");
}
