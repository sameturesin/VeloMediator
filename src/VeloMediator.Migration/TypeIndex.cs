using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Migration;

/// <summary>An interface of MediatR that a type implements, directly or through others, with its type arguments as text.</summary>
internal sealed record Role(string Name, string[] Arguments);

/// <summary>
/// The types of the whole solution, found by their names in the source code. The tool does not compile anything, so it also works when
/// packages are missing or the solution does not build.
/// </summary>
internal sealed class TypeIndex
{
    /// <summary>The types of MediatR 12, from its public documentation, with the number of their type parameters.</summary>
    private static readonly HashSet<(string, int)> s_mediatR =
    [
        ("IBaseRequest", 0), ("IRequest", 0), ("IRequest", 1), ("INotification", 0), ("IStreamRequest", 1), ("Unit", 0),
        ("IMediator", 0), ("ISender", 0), ("IPublisher", 0),
        ("IRequestHandler", 1), ("IRequestHandler", 2), ("INotificationHandler", 1), ("NotificationHandler", 1), ("IStreamRequestHandler", 2),
        ("IPipelineBehavior", 2), ("IStreamPipelineBehavior", 2), ("RequestHandlerDelegate", 1), ("StreamHandlerDelegate", 1),
        ("INotificationPublisher", 0), ("NotificationHandlerExecutor", 0),
    ];

    private readonly HashSet<string> _processors = [];
    private readonly HashSet<string> _openPreProcessors = [];
    private readonly Dictionary<(string Name, int Arity), List<(SourceFile File, TypeDeclarationSyntax Declaration, string Namespace)>> _types = [];

    public TypeIndex(IReadOnlyCollection<SourceFile> files)
    {
        foreach (var file in files)
        {
            foreach (var type in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var key = (type.Identifier.ValueText, type.TypeParameterList?.Parameters.Count ?? 0);
                if (!_types.TryGetValue(key, out var list))
                {
                    _types[key] = list = [];
                }

                list.Add((file, type, NamespaceOf(type)));
            }
        }

        SharedSenders = [.. files.SelectMany(f => f.Root.DescendantNodes().OfType<MemberDeclarationSyntax>().SelectMany(m => m switch
        {
            PropertyDeclarationSyntax p when IsSender(f, p.Type) => (IEnumerable<string>)[p.Identifier.ValueText],
            FieldDeclarationSyntax d when IsSender(f, d.Declaration.Type) && !d.Modifiers.Any(SyntaxKind.PrivateKeyword) && d.Modifiers.Count > 0 => d.Declaration.Variables.Select(static v => v.Identifier.ValueText),
            _ => [],
        }))];
        foreach (var type in _types.Values.SelectMany(static t => t))
        {
            if (ProcessorRewriter.Read(type.File, this, type.Declaration) is { } processor)
            {
                _processors.Add(type.Declaration.Identifier.ValueText);
                if (processor.IsOpenPre)
                {
                    _openPreProcessors.Add(type.Declaration.Identifier.ValueText);
                }
            }
        }
    }

    /// <summary>Names of properties and fields that a class in another file can inherit, such as <c>protected ISender Mediator</c> of a base controller.</summary>
    public IReadOnlyCollection<string> SharedSenders { get; }

    /// <summary>The pre- and post-processors that become behaviors.</summary>
    public IReadOnlySet<string> Processors => _processors;

    public IReadOnlySet<string> OpenPreProcessors => _openPreProcessors;

    /// <summary>The type of the response of a request, as text, or null when the type is not a request of this solution.</summary>
    public string? ResponseOf(SourceFile file, TypeSyntax request)
        => RolesOf(file, request).FirstOrDefault(static r => r.Name == "IRequest") is { } role ? role.Arguments.FirstOrDefault() ?? "Unit" : null;

    public bool IsSender(SourceFile file, TypeSyntax type) => LastName(type) is { Identifier.ValueText: "IMediator" or "ISender" or "IPublisher" } name && IsMediatR(file, name);

    public static string NamespaceOf(SyntaxNode node)
        => string.Join('.', node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(static n => n.Name.ToString()));

    public static int ArityOf(SimpleNameSyntax name) => name is GenericNameSyntax generic ? generic.TypeArgumentList.Arguments.Count : 0;

    public bool Declares(string name, int arity) => _types.ContainsKey((name, arity));

    /// <summary>Must this file say which of the two types it means, once it imports VeloMediator? A type in its own namespace always wins.</summary>
    public bool IsAmbiguous(string name, int arity, string fileNamespace)
        => _types.TryGetValue((name, arity), out var found)
            && !found.Any(t => t.Namespace.Length == 0 || fileNamespace == t.Namespace || fileNamespace.StartsWith(t.Namespace + ".", StringComparison.Ordinal));

    public IEnumerable<Project> ProjectsWith(string name) => _types.Where(t => t.Key.Name == name).SelectMany(static t => t.Value).Select(static t => t.File.Project).Distinct();

    public static SimpleNameSyntax? LastName(TypeSyntax type) => type switch
    {
        SimpleNameSyntax simple => simple,
        QualifiedNameSyntax qualified => qualified.Right,
        AliasQualifiedNameSyntax alias => alias.Name,
        NullableTypeSyntax nullable => LastName(nullable.ElementType),
        _ => null,
    };

    /// <summary>Is this one of the types of MediatR, and not one of the solution with the same name?</summary>
    public bool IsMediatR(SourceFile file, SimpleNameSyntax name) => name.Parent switch
    {
        QualifiedNameSyntax q when q.Right == name => q.Left.ToString() is "MediatR" or "global::MediatR",
        MemberAccessExpressionSyntax m when m.Name == name => m.Expression.ToString() is "MediatR" or "global::MediatR",
        NameColonSyntax or NameEqualsSyntax => false,
        _ => file.SeesMediatR && !Declares(name.Identifier.ValueText, ArityOf(name)),
    } && s_mediatR.Contains((name.Identifier.ValueText, ArityOf(name)));

    /// <summary>All interfaces of MediatR behind a type, also those that it reaches through interfaces and base classes of the solution.</summary>
    public IReadOnlyList<Role> RolesOf(SourceFile file, TypeDeclarationSyntax type) => [.. RolesOf(file, type, null, 0).DistinctBy(static r => $"{r.Name}<{string.Join(',', r.Arguments)}>")];

    public IEnumerable<Role> RolesOf(SourceFile file, TypeSyntax type, Dictionary<string, string>? names = null, int depth = 0)
    {
        if (LastName(type) is not { } name || depth > 20)
        {
            yield break;
        }

        string[] arguments = name is GenericNameSyntax generic ? [.. generic.TypeArgumentList.Arguments.Select(a => Substitute(a, names))] : [];
        if (IsMediatR(file, name))
        {
            yield return new Role(name.Identifier.ValueText, arguments);
        }
        else if (_types.TryGetValue((name.Identifier.ValueText, arguments.Length), out var found))
        {
            foreach (var role in found.SelectMany(t => RolesOf(t.File, t.Declaration, arguments, depth + 1)))
            {
                yield return role;
            }
        }
    }

    private IEnumerable<Role> RolesOf(SourceFile file, TypeDeclarationSyntax type, string[]? arguments, int depth)
    {
        Dictionary<string, string>? names = null;
        if (arguments is not null && type.TypeParameterList is { } parameters)
        {
            names = parameters.Parameters.Select((p, i) => (p.Identifier.ValueText, arguments[i])).ToDictionary(static p => p.ValueText, static p => p.Item2);
        }

        return type.BaseList?.Types.SelectMany(b => RolesOf(file, b.Type, names, depth)) ?? [];
    }

    private static string Substitute(TypeSyntax type, Dictionary<string, string>? names)
        => names is null ? type.ToString() : string.Concat(type.DescendantTokens().Select(t => names.TryGetValue(t.ValueText, out var value) ? value : t.ToString() + t.TrailingTrivia.ToString()));
}
