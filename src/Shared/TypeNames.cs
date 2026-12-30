namespace VeloMediator.Internal;

/// <summary>
/// Names of messages and handlers for logs, traces and stored keys. Compiled into each package that needs it. Only generic types are
/// special: <see cref="System.Reflection.MemberInfo.Name"/> hides their arguments, and <see cref="Type.FullName"/> contains the version of each assembly, so a
/// stored key would change with every release.
/// </summary>
internal static class TypeNames
{
    /// <summary>For people: <c>EntityCreated&lt;Order&gt;</c>.</summary>
    public static string Short(Type type)
        => type.IsGenericType && type.Name.IndexOf('`', StringComparison.Ordinal) is > 0 and var end
            ? $"{type.Name[..end]}<{string.Join(", ", type.GetGenericArguments().Select(Short))}>"
            : type.Name;

    /// <summary>Unique, and the same in every version: <c>Shop.EntityCreated`1[Shop.Order]</c>.</summary>
    public static string Full(Type type) => type.IsGenericType ? type.ToString() : type.FullName ?? type.Name;
}
