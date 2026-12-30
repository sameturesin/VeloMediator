using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace VeloMediator.Generator;

/// <summary>
/// Compares the outbox messages of a project with those in stored-messages.txt. The outbox may still hold messages that an older version has
/// written, so their form is a contract like a public API (ADR 0025). A project without that file is not checked.
/// </summary>
internal static class StoredMessages
{
    public const string FileName = "stored-messages.txt";
    public const string GeneratedName = "VeloMediator.StoredMessages.g.cs";
    private const string UpdateProperty = "build_property.VeloMediatorUpdateStoredMessages";

    private static readonly string[] Texts = ["string", "char", "System.Guid", "System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeOnly", "System.TimeSpan", "System.Uri"];

    public static bool IsFile(AdditionalText file) => Path.GetFileName(file.Path).Equals(FileName, StringComparison.OrdinalIgnoreCase);

    public static bool IsUpdate(AnalyzerConfigOptionsProvider options)
        => options.GlobalOptions.TryGetValue(UpdateProperty, out var value) && value.Equals("true", StringComparison.OrdinalIgnoreCase);

    public static void Analyze(CompilationAnalysisContext context, State state)
    {
        if (context.Options.AdditionalFiles.FirstOrDefault(IsFile) is not { } file || file.GetText(context.CancellationToken) is not { } text)
        {
            return;
        }

        var stored = Parse(text);
        var isUpdate = IsUpdate(context.Options.AnalyzerConfigOptionsProvider);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, type, location) in Find(context.Compilation, state.Notifications.Concat(state.Handlers.Select(static h => h.Message)), state.Handlers))
        {
            if (!known.Add(name))
            {
                continue; // two types with one name are an exception when the application starts
            }

            var now = Read(type);
            var before = stored.FirstOrDefault(s => s.Name == name);
            var problems = before is null ? [] : Compare(before, now).ToArray();
            foreach (var problem in problems)
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.StoredMessageChanged, location, name, problem));
            }

            if (problems.Length == 0 && !isUpdate && (before is null || !before.Equals(now)))
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.StoredMessageNotRecorded, location, name));
            }
        }

        foreach (var gone in stored.Where(s => !known.Contains(s.Name)))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.StoredMessageGone, Location.Create(file.Path, gone.Span, text.Lines.GetLinePositionSpan(gone.Span)), gone.Name));
        }
    }

    /// <summary>
    /// A generated file with the new content of stored-messages.txt in a comment, from which VeloMediator.targets copies it, or null when the
    /// project stores no messages. Changes that old messages cannot follow, and messages that are gone, stay as they were: accepting those
    /// is a decision, not a routine.
    /// </summary>
    public static string? Update(Compilation compilation, SourceText? file, CancellationToken cancellationToken)
    {
        var handlers = Discovery.OwnMessages(compilation, cancellationToken).ToArray();
        var own = Discovery.AllTypes(compilation.Assembly.GlobalNamespace, cancellationToken).Where(static t => Discovery.IsConcrete(t) && !Discovery.IsGeneric(t));
        var all = (file is null ? [] : Parse(file)).ToDictionary(static s => s.Name, StringComparer.Ordinal);
        foreach (var (name, type, _) in Find(compilation, own.Concat(handlers.Select(static h => h.Message)), handlers).GroupBy(static m => m.Name).Select(static g => g.First()))
        {
            var now = Read(type);
            all[name] = !all.TryGetValue(name, out var before) || !Compare(before, now).Any() ? new(name, now.Members) : before;
        }

        if (all.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder("# The form of the messages that this project stores in an outbox. Commit this file.\n# To update it: dotnet build -p:VeloMediatorUpdateStoredMessages=true\n");
        foreach (var message in all.Values.OrderBy(static m => m.Name, StringComparer.Ordinal))
        {
            text.Append('\n').Append(message.Name).Append('\n');
            foreach (var member in message.Members)
            {
                text.Append("  ").Append(member.Path).Append(": ").Append(member.Value).Append('\n');
            }
        }

        return $"// <auto-generated/>\n/*stored\n{text.Replace("*/", "* /").ToString().TrimEnd()}\nstored*/\n";
    }

    /// <summary>
    /// The messages that are declared here, and those that are handled here but declared in a project without this analyzer, such as a
    /// project that has only contracts.
    /// </summary>
    private static IEnumerable<(string Name, INamedTypeSymbol Type, Location? Location)> Find(Compilation compilation, IEnumerable<ITypeSymbol> types, IReadOnlyCollection<HandledMessage> handlers)
        => types.OfType<INamedTypeSymbol>().Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .Where(t => Discovery.IsConcrete(t) && !Discovery.IsGeneric(t) && t.AllInterfaces.Any(static i => Discovery.Is(i, "IOutboxMessage"))
                && (IsOwn(t) || !t.ContainingAssembly.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => r.Name == "VeloMediator"))))
            .Select(t => (Name: NameOf(t)!, Type: t, Location: (IsOwn(t) ? t : handlers.First(h => SymbolEqualityComparer.Default.Equals(h.Message, t)).Handler).Locations.FirstOrDefault(static l => l.IsInSource)))
            .Where(static m => !string.IsNullOrWhiteSpace(m.Name))
            .OrderBy(static m => m.Name, StringComparer.Ordinal).ThenBy(static m => m.Type.ToDisplayString(), StringComparer.Ordinal);

    private static bool IsOwn(ITypeSymbol type) => type.Locations.Any(static l => l.IsInSource);

    private static string? NameOf(ITypeSymbol type)
        => type.GetAttributes().FirstOrDefault(static a => a.AttributeClass is { } c && Discovery.Is(c, "MessageNameAttribute")) is { ConstructorArguments.Length: 1 } attribute
            ? attribute.ConstructorArguments[0].Value as string : null;

    private static List<StoredForm> Parse(SourceText text)
    {
        List<StoredForm> all = [];
        foreach (var line in text.Lines)
        {
            var content = line.ToString();
            if (string.IsNullOrWhiteSpace(content) || content[0] == '#')
            {
                continue;
            }

            if (!char.IsWhiteSpace(content[0]))
            {
                all.Add(new(content.Trim(), []) { Span = line.Span });
            }
            else if (all.Count > 0 && content.LastIndexOf(": ", StringComparison.Ordinal) is > 0 and var at)
            {
                all[all.Count - 1].Members.Add(new(content.Substring(0, at).Trim(), content.Substring(at + 2).Trim(), IsOptional: false));
            }
        }

        return [.. all.GroupBy(static m => m.Name).Select(static g => g.First())];
    }

    /// <summary>What would go wrong when the present class reads a message of the old form.</summary>
    private static IEnumerable<LocalizableString> Compare(StoredForm before, StoredForm now)
    {
        var (old, current) = (before.ToLookup(), now.ToLookup());
        List<string> done = []; // what is below a new or changed member is not a problem of its own
        foreach (var member in now.Members)
        {
            if (done.Exists(d => IsBelow(member.Path, d)))
            {
                continue;
            }

            if (!old.TryGetValue(member.Path, out var value))
            {
                done.Add(member.Path);
                var gone = before.Members.FirstOrDefault(m => !current.ContainsKey(m.Path) && ParentOf(m.Path) == ParentOf(member.Path) && !IsDerived(m.Path));
                if (gone is not null && !IsDerived(member.Path))
                {
                    yield return Diagnostics.Reason("Renamed", member.Path, gone.Path);
                }
                else if (!member.IsOptional)
                {
                    yield return Diagnostics.Reason("Added", member.Path);
                }
            }
            else if (!CanRead(value, member.Value))
            {
                done.Add(member.Path);
                yield return Diagnostics.Reason("Changed", member.Path, value, member.Value);
            }
        }

        // A property that is gone is ignored in old messages. A kind of object that is gone cannot be created.
        foreach (var member in before.Members.Where(m => IsDerived(m.Path) && !current.ContainsKey(m.Path) && !done.Exists(d => IsBelow(m.Path, d))))
        {
            yield return Diagnostics.Reason("Removed", member.Path);
        }
    }

    private static bool IsBelow(string path, string parent) => path.Length > parent.Length && path.StartsWith(parent, StringComparison.Ordinal) && path[parent.Length] is '.' or '[' or '{' or '<';

    private static bool IsDerived(string path) => path.EndsWith(">", StringComparison.Ordinal);

    private static string ParentOf(string path) => path.LastIndexOf('.') is > 0 and var at ? path.Substring(0, at) : "";

    private static bool CanRead(string old, string now)
    {
        if (old == now)
        {
            return true;
        }

        var (wasNullable, isNullable) = (old.EndsWith("?", StringComparison.Ordinal), now.EndsWith("?", StringComparison.Ordinal));
        if (wasNullable && !isNullable)
        {
            return false;
        }

        (old, now) = (old.TrimEnd('?'), now.TrimEnd('?'));
        if (EnumOf(old) is var (oldAsText, oldMembers) && EnumOf(now) is var (nowAsText, nowMembers))
        {
            return (nowAsText || !oldAsText) && oldMembers.All(nowMembers.Contains); // one that reads names reads numbers too
        }

        return old == now || (now == "string" && Texts.Contains(old)) || (now, old) is ("double", "float")
            || (Range(old) is var (oldBits, oldIsSigned) && (now == "decimal" || (now == "double" && oldBits <= 32)
                || (Range(now) is var (bits, isSigned) && (oldIsSigned == isSigned ? bits >= oldBits : isSigned && bits > oldBits))));

        static (bool AsText, string[] Members)? EnumOf(string value)
            => value.StartsWith("enum(", StringComparison.Ordinal) ? (false, Members(value, 5))
                : value.StartsWith("enum as text(", StringComparison.Ordinal) ? (true, Members(value, 13)) : null;

        static string[] Members(string value, int start) => value.Substring(start).TrimEnd(')').Split([", "], StringSplitOptions.RemoveEmptyEntries);

        static (int Bits, bool IsSigned)? Range(string type) => type switch
        {
            "sbyte" => (8, true),
            "short" => (16, true),
            "int" => (32, true),
            "long" => (64, true),
            "byte" => (8, false),
            "ushort" => (16, false),
            "uint" => (32, false),
            "ulong" => (64, false),
            _ => null,
        };
    }

    private static StoredForm Read(INamedTypeSymbol message)
    {
        List<StoredMember> members = [];
        AddMembers(message, "", [(message, "")], members);
        return new(NameOf(message)!, members);
    }

    /// <summary>The properties that System.Text.Json reads, by its rules and with the names in the JSON.</summary>
    private static void AddMembers(INamedTypeSymbol type, string path, ImmutableArray<(ITypeSymbol Type, string Path)> outer, List<StoredMember> members)
    {
        var constructor = type.InstanceConstructors.FirstOrDefault(static c => Has(c, "JsonConstructorAttribute"))
            ?? type.InstanceConstructors.FirstOrDefault(static c => c.Parameters.IsEmpty && c.DeclaredAccessibility == Accessibility.Public)
            ?? (type.InstanceConstructors.Count(static c => c.DeclaredAccessibility == Accessibility.Public) == 1 ? type.InstanceConstructors.First(static c => c.DeclaredAccessibility == Accessibility.Public) : null);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<IPropertySymbol>();
        for (var t = type; t is not null; t = t.BaseType)
        {
            // The properties of a base type come first, as in the source.
            properties.InsertRange(0, t.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic && !p.IsIndexer && p.GetMethod is not null && seen.Add(p.Name)));
        }

        foreach (var property in properties)
        {
            var isIncluded = Has(property, "JsonIncludeAttribute");
            if ((property.DeclaredAccessibility != Accessibility.Public && !isIncluded) || Has(property, "JsonExtensionDataAttribute") || IsIgnored(property))
            {
                continue;
            }

            var parameter = constructor?.Parameters.FirstOrDefault(p => p.Name.Equals(property.Name, StringComparison.OrdinalIgnoreCase));
            if (parameter is null && !(property.SetMethod is { } set && (set.DeclaredAccessibility == Accessibility.Public || isIncluded)))
            {
                continue; // written, but never read
            }

            var name = Argument(property, "JsonPropertyNameAttribute") as string ?? property.Name;
            var own = path.Length == 0 ? name : $"{path}.{name}";
            var isOptional = !property.IsRequired && !Has(property, "JsonRequiredAttribute")
                && (IsNullable(property.Type) || (parameter is not null ? parameter.HasExplicitDefaultValue : HasInitializer(property)));
            Add(property.Type, own, Argument(property, "JsonConverterAttribute") as ITypeSymbol, isOptional, outer, members);
        }
    }

    private static void Add(ITypeSymbol type, string path, ITypeSymbol? converter, bool isOptional, ImmutableArray<(ITypeSymbol Type, string Path)> outer, List<StoredMember> members)
    {
        var suffix = IsNullable(type) ? "?" : "";
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        converter ??= Argument(type, "JsonConverterAttribute") as ITypeSymbol;
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } choice && converter is null or { Name: "JsonStringEnumConverter" })
        {
            var values = choice.GetMembers().OfType<IFieldSymbol>().Where(static f => f.HasConstantValue)
                .Select(static f => (f.Name, Value: Convert.ToDecimal(f.ConstantValue, System.Globalization.CultureInfo.InvariantCulture)))
                .OrderBy(static f => f.Value).ThenBy(static f => f.Name, StringComparer.Ordinal).Select(static f => $"{f.Name} = {f.Value}");
            Line($"enum{(converter is null ? "" : " as text")}({string.Join(", ", values)})");
        }
        else if (converter is not null)
        {
            Line($"converted by {converter.ToDisplayString(WithoutNullable)}");
        }
        else if (type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte, Rank: 1 })
        {
            Line("bytes");
        }
        else if (type.SpecialType is > SpecialType.System_Object and <= SpecialType.System_String || type.SpecialType == SpecialType.System_DateTime)
        {
            Line(type.SpecialType == SpecialType.System_DateTime ? "System.DateTime" : type.ToDisplayString(WithoutNullable));
        }
        else if ((Interface(type, "IDictionary`2") ?? Interface(type, "IReadOnlyDictionary`2")) is { } map)
        {
            Line($"map by {map.TypeArguments[0].ToDisplayString(WithoutNullable)}");
            Add(map.TypeArguments[1], path + "{}", null, true, outer, members);
        }
        else if (((type as IArrayTypeSymbol)?.ElementType ?? Interface(type, "IEnumerable`1")?.TypeArguments[0]) is { } element)
        {
            Line("list");
            Add(element, path + "[]", null, true, outer, members);
        }
        else if (type is not INamedTypeSymbol named || IsFramework(type))
        {
            Line(type.ToDisplayString(WithoutNullable));
        }
        else if (outer.FirstOrDefault(o => SymbolEqualityComparer.Default.Equals(o.Type, type)) is { Type: not null } same)
        {
            Line($"same as {(same.Path.Length == 0 ? "the message" : same.Path)}");
        }
        else
        {
            Line("object");
            var inner = outer.Add((type, path));
            AddMembers(named, path, inner, members);
            foreach (var derived in type.GetAttributes().Where(static a => IsJson(a, "JsonDerivedTypeAttribute") && a.ConstructorArguments.Length == 2))
            {
                if (derived.ConstructorArguments[0].Value is INamedTypeSymbol kind)
                {
                    var place = $"{path}<{derived.ConstructorArguments[1].Value}>";
                    members.Add(new(place, "object", IsOptional: true));
                    AddMembers(kind, place, inner.Add((kind, place)), members);
                }
            }
        }

        void Line(string value) => members.Add(new(path, value + suffix, isOptional));
    }

    private static readonly SymbolDisplayFormat WithoutNullable = SymbolDisplayFormat.CSharpErrorMessageFormat
        .RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier | SymbolDisplayMiscellaneousOptions.IncludeNotNullableReferenceTypeModifier);

    /// <summary>Code without nullable annotations says nothing, so null must be expected.</summary>
    private static bool IsNullable(ITypeSymbol type)
        => type.IsValueType ? type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T : type.NullableAnnotation != NullableAnnotation.NotAnnotated;

    /// <summary>
    /// Outside of this project only the type is visible. A property that cannot be null and is not required must have an initializer there,
    /// or that project would have a warning. For a value type nothing is known.
    /// </summary>
    private static bool HasInitializer(IPropertySymbol property)
        => property.DeclaringSyntaxReferences.IsEmpty ? !property.Type.IsValueType : property.DeclaringSyntaxReferences.Any(static r => r.GetSyntax() is PropertyDeclarationSyntax { Initializer: not null });

    private static INamedTypeSymbol? Interface(ITypeSymbol type, string metadataName)
        => type.AllInterfaces.Concat(type is INamedTypeSymbol { TypeKind: TypeKind.Interface } self ? [self] : [])
            .FirstOrDefault(i => i.OriginalDefinition.MetadataName == metadataName && i.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic");

    private static bool IsFramework(ITypeSymbol type)
    {
        var space = type.ContainingNamespace;
        while (space is { IsGlobalNamespace: false, ContainingNamespace.IsGlobalNamespace: false })
        {
            space = space.ContainingNamespace;
        }

        return space is { Name: "System" };
    }

    private static bool IsIgnored(ISymbol symbol)
        => symbol.GetAttributes().FirstOrDefault(static a => IsJson(a, "JsonIgnoreAttribute")) is { } attribute
            // Never, WhenWritingDefault and WhenWritingNull leave the property in the contract. Always, WhenWriting and WhenReading do not.
            && !attribute.NamedArguments.Any(static a => a.Key == "Condition" && a.Value.Value is 0 or 2 or 3);

    private static bool Has(ISymbol symbol, string attribute) => symbol.GetAttributes().Any(a => IsJson(a, attribute));

    private static object? Argument(ISymbol symbol, string attribute)
        => symbol.GetAttributes().FirstOrDefault(a => IsJson(a, attribute)) is { ConstructorArguments.Length: 1 } found ? found.ConstructorArguments[0].Value : null;

    private static bool IsJson(AttributeData attribute, string name) => attribute.AttributeClass is { } c && c.Name == name && c.ContainingNamespace.ToDisplayString() == "System.Text.Json.Serialization";

    /// <param name="Path">Where the value is in the JSON: Lines[].Count, Prices{}, Shape&lt;circle&gt;.Radius.</param>
    /// <param name="Value">What is there.</param>
    /// <param name="IsOptional">Does a message without it still make sense? Not known for the old form, and not needed there.</param>
    private sealed record StoredMember(string Path, string Value, bool IsOptional);

    private sealed class StoredForm(string name, List<StoredMember> members)
    {
        public string Name { get; } = name;

        public List<StoredMember> Members { get; } = members;

        /// <summary>The line with the name.</summary>
        public TextSpan Span { get; set; }

        public Dictionary<string, string> ToLookup() => Members.GroupBy(static m => m.Path).ToDictionary(static g => g.Key, static g => g.First().Value, StringComparer.Ordinal);

        /// <summary>The order of the properties means nothing in JSON.</summary>
        public bool Equals(StoredForm other)
        {
            var (a, b) = (ToLookup(), other.ToLookup());
            return a.Count == b.Count && a.All(m => b.TryGetValue(m.Key, out var value) && value == m.Value);
        }
    }
}
