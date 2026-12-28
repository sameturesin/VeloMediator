using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace VeloMediator.Migration;

/// <summary>Changes the using directives and the names of the interfaces, and calls of the mediator whose result is not awaited at once.</summary>
internal sealed class NameRewriter(SourceFile file, TypeIndex index, bool commandsAndQueries)
{
    private static readonly HashSet<(string Name, int Arity)> s_veloMediator =
        [.. typeof(IMediator).Assembly.GetExportedTypes().Where(static t => t is { Namespace: "VeloMediator", IsNested: false }).Select(static t => (t.Name.Split('`')[0], t.GetGenericArguments().Length))];

    private static readonly Dictionary<string, string> s_advice = new()
    {
        ["IRequestPreProcessor"] = "This pre-processor could not be changed into a behavior. Write a behavior that does the work before next.Invoke.",
        ["IRequestPostProcessor"] = "This post-processor could not be changed into a behavior. Write a behavior that does the work after next.Invoke.",
        ["IRequestExceptionHandler"] = "Exception handlers have no counterpart. Write a behavior with try and catch.",
        ["IRequestExceptionAction"] = "Exception actions have no counterpart. Write a behavior with try and catch.",
        ["INotificationPublisher"] = "A publisher for the whole application has no counterpart. Each notification chooses its strategy with [NotificationStrategy].",
        ["NotificationHandlerExecutor"] = "A publisher for the whole application has no counterpart. Each notification chooses its strategy with [NotificationStrategy].",
        ["ServiceFactory"] = "ServiceFactory has no counterpart. Use IServiceProvider.",
        ["NotificationHandler"] = "This base class has no counterpart. Implement INotificationHandler.",
    };

    private static readonly string[] s_senders = ["IMediator", "ISender", "IPublisher"];

    private readonly Edits _edits = file.Edits;

    /// <summary>The name of a type of VeloMediator as this file has to write it.</summary>
    public string NameOf(string name, int arity) => file.Qualify || index.Declares(name, arity) ? "VeloMediator." + name : name;

    /// <summary>Does the file use a type of the solution that would be ambiguous next to <c>using VeloMediator;</c>?</summary>
    public bool HasConflict()
    {
        var names = file.Root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault() is { } n
            ? string.Join('.', n.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(static x => x.Name.ToString())) : "";
        return file.Root.DescendantNodes().OfType<SimpleNameSyntax>().Any(name => IsUse(name)
            && s_veloMediator.Contains((name.Identifier.ValueText, TypeIndex.ArityOf(name))) && index.IsAmbiguous(name.Identifier.ValueText, TypeIndex.ArityOf(name), names));
    }

    /// <summary>Does the file need the namespace at all?</summary>
    public bool UsesMediatR() => Names().Any() || HasProcessor() || file.Root.DescendantNodes().Any(static n => n is IdentifierNameSyntax { Identifier.ValueText: "AddMediatR" });

    public void Rewrite()
    {
        foreach (var name in Names())
        {
            Rewrite(name);
        }

        foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>().Where(n => IsUse(n) && !(n.FirstAncestorOrSelf<BaseListSyntax>()?.Parent is TypeDeclarationSyntax t && index.Processors.Contains(t.Identifier.ValueText))))
        {
            if ((file.SeesMediatR || file.HasPipelineUsing) && s_advice.TryGetValue(name.Identifier.ValueText, out var advice) && !index.Declares(name.Identifier.ValueText, TypeIndex.ArityOf(name)))
            {
                file.Report(name, advice);
            }
        }

        foreach (var type in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            var bases = type.BaseList?.Types.Select(static b => TypeIndex.LastName(b.Type)).OfType<SimpleNameSyntax>().Where(n => index.IsMediatR(file, n)).ToArray() ?? [];
            if (bases.FirstOrDefault(static b => s_senders.Contains(b.Identifier.ValueText)) is { } own)
            {
                file.Report(type, $"'{type.Identifier.ValueText}' implements {own.Identifier.ValueText} itself. Change its members by hand; for tests there is VeloMediator.Testing.");
            }
        }

        RewriteCalls();
    }

    public void RewriteUsings(bool globalUsingIsRemoved)
    {
        foreach (var directive in file.Usings.Where(static u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None)))
        {
            var isGlobal = !directive.GlobalKeyword.IsKind(SyntaxKind.None);
            if (SourceFile.IsPlain(directive, "MediatR"))
            {
                if (isGlobal ? globalUsingIsRemoved : file.Qualify)
                {
                    RemoveLine(directive);
                }
                else
                {
                    _edits.ReplaceAll(directive.NamespaceOrType.Span, "VeloMediator");
                }
            }
            else if (directive.NamespaceOrType.ToString() is "MediatR.Pipeline" or "MediatR.NotificationPublishers" or "MediatR.Extensions.Microsoft.DependencyInjection" or "MediatR.Registration")
            {
                RemoveLine(directive);
            }
        }

        // AddMediatR is found without a using directive; AddMediator is not.
        if (!file.Qualify && !file.HasOwnUsing && (globalUsingIsRemoved || !file.Project.HasGlobalUsing) && UsesMediatR() && NeedsNamespace())
        {
            AddUsing();
        }
        else if (file.Qualify && file.Root.DescendantNodes().Any(static n => n is IdentifierNameSyntax { Identifier.ValueText: "AddMediatR" }))
        {
            file.Report(file.Root, "Add 'using VeloMediator;' for AddMediator, and write the types that are ambiguous then with their namespace.");
        }
    }

    private bool HasProcessor() => file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>().Any(t => ProcessorRewriter.Read(file, index, t) is not null);

    // A file with only qualified names needs no directive.
    private bool NeedsNamespace() => HasProcessor() || Names().Any(static n => n.Parent is not QualifiedNameSyntax) || file.Root.DescendantNodes().Any(static n => n is IdentifierNameSyntax { Identifier.ValueText: "AddMediatR" });

    private void AddUsing()
    {
        var position = file.Root.Usings.LastOrDefault() is { } last ? last.FullSpan.End : file.Root.Externs.LastOrDefault()?.FullSpan.End ?? 0;
        _edits.Insert(position, $"using VeloMediator;{file.NewLine}");
    }

    private void RemoveLine(SyntaxNode node) => _edits.ReplaceAll(TextSpan.FromBounds(node.SpanStart, node.FullSpan.End), "");

    private IEnumerable<SimpleNameSyntax> Names() => file.Root.DescendantNodes().OfType<SimpleNameSyntax>().Where(n => IsUse(n) && index.IsMediatR(file, n));

    /// <summary>Not the name of a member behind a dot, which only looks like a type.</summary>
    private static bool IsUse(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax m when m.Name == name => m.Expression.ToString() is "MediatR" or "global::MediatR",
        QualifiedNameSyntax q when q.Right == name => q.Left.ToString() is "MediatR" or "global::MediatR",
        MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax => false,

        // "Unit" is also a popular name for a property.
        ExpressionSyntax and not (TypeSyntax or TypeOfExpressionSyntax or DefaultExpressionSyntax or CastExpressionSyntax) when name.Identifier.ValueText == "Unit"
            => name.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Value" or "Task" },
        ArgumentSyntax or EqualsValueClauseSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax => name is GenericNameSyntax,
        _ => !name.IsVar,
    };

    private void Rewrite(SimpleNameSyntax name)
    {
        var arity = TypeIndex.ArityOf(name);
        var old = name.Identifier.ValueText;
        if (old == "IBaseRequest")
        {
            RewriteBaseRequest(name);
            return;
        }

        var changed = old switch
        {
            "IStreamRequest" => "IStreamQuery",
            "IStreamRequestHandler" => "IStreamQueryHandler",
            "IStreamPipelineBehavior" => "IStreamBehavior",
            "IRequest" => KindOf(name) ?? old,
            _ => old,
        };
        var isVoid = arity == 0 && old == "IRequest";
        var newArity = isVoid ? 1 : arity;

        if (name.Parent is QualifiedNameSyntax { Left: var left } qualified && qualified.Right == name)
        {
            _edits.Replace(left.Span, "VeloMediator");
            Replace(changed);
        }
        else if (name.Parent is MemberAccessExpressionSyntax { Expression: var expression } access && access.Name == name)
        {
            _edits.Replace(expression.Span, "VeloMediator");
            Replace(changed);
        }
        else
        {
            Replace(NameOf(changed, newArity));
        }

        if (isVoid)
        {
            _edits.Insert(name.Span.End, $"<{NameOf("Unit", 0)}>");
        }
        else if (old == "IRequestHandler" && name is GenericNameSyntax { TypeArgumentList.Arguments: { Count: 1 } arguments })
        {
            _edits.Insert(arguments[0].Span.End, arguments[0] is OmittedTypeArgumentSyntax ? "," : $", {NameOf("Unit", 0)}");
        }
        else if (old == "Unit" && name.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Task" } unit && unit.Expression == name)
        {
            // In a Handle method this is replaced once more.
            _edits.ReplaceAll(unit.Span, $"Task.FromResult({NameOf("Unit", 0)}.Value)");
        }

        void Replace(string text)
        {
            if (text != old)
            {
                _edits.Replace(name.Identifier.Span, text);
            }
        }
    }

    /// <summary>VeloMediator has no interface for a request of any type: Send takes an object there.</summary>
    private void RewriteBaseRequest(SimpleNameSyntax name)
    {
        var type = name.Parent is QualifiedNameSyntax or MemberAccessExpressionSyntax ? (ExpressionSyntax)name.Parent : name;
        switch (type.Parent)
        {
            case TypeConstraintSyntax { Parent: TypeParameterConstraintClauseSyntax { Constraints.Count: 1 } }:
                _edits.ReplaceAll(type.Span, "notnull");
                break;
            case TypeConstraintSyntax when type.Ancestors().OfType<TypeDeclarationSyntax>().First() is var owner && index.RolesOf(file, owner).Any(static r => r.Name.EndsWith("Behavior", StringComparison.Ordinal)):
                break; // The constraint of a behavior is rewritten with the behavior.
            case ParameterSyntax or VariableDeclarationSyntax or PropertyDeclarationSyntax or MethodDeclarationSyntax or NullableTypeSyntax or TypeArgumentListSyntax or ArrayTypeSyntax or CastExpressionSyntax:
                _edits.ReplaceAll(type.Span, "object");
                break;
            default:
                file.Report(name, "IBaseRequest has no counterpart. Use IRequest<TResponse>, or an interface of your own.");
                break;
        }
    }

    /// <summary>PlaceOrderCommand becomes a command and GetOrderQuery a query, if the user wants that.</summary>
    private string? KindOf(SimpleNameSyntax name)
    {
        if (!commandsAndQueries || name.FirstAncestorOrSelf<BaseTypeSyntax>() is not { Parent.Parent: TypeDeclarationSyntax type } direct || TypeIndex.LastName(direct.Type) != name)
        {
            return null;
        }

        return type.Identifier.ValueText.EndsWith("Command", StringComparison.Ordinal) ? "ICommand"
            : type.Identifier.ValueText.EndsWith("Query", StringComparison.Ordinal) ? "IQuery"
            : null;
    }

    private void RewriteCalls()
    {
        var receivers = SendersOf(file.Root);
        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var (receiver, member) = call.Expression switch
            {
                MemberAccessExpressionSyntax m => (m.Expression, m.Name),
                MemberBindingExpressionSyntax b when call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>() is { } c => (c.Expression, b.Name),
                _ => (null, null),
            };
            if (receiver is null || member!.Identifier.ValueText is not ("Send" or "Publish" or "CreateStream") || !IsSender(receiver, receivers))
            {
                continue;
            }

            if (member.Identifier.ValueText == "CreateStream")
            {
                _edits.Replace(member.Identifier.Span, "Stream");
            }
            else if (NeedsTask(call))
            {
                _edits.Insert(call.Span.End, ".AsTask()");
            }
        }
    }

    /// <summary>The names of the fields, properties, parameters and variables that hold a mediator.</summary>
    private HashSet<string> SendersOf(SyntaxNode root)
    {
        HashSet<string> names = [.. index.SharedSenders];
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case ParameterSyntax { Type: { } type } p when IsSenderType(type):
                    names.Add(p.Identifier.ValueText);
                    break;
                case PropertyDeclarationSyntax p when IsSenderType(p.Type):
                    names.Add(p.Identifier.ValueText);
                    break;
                case VariableDeclarationSyntax v:
                    names.UnionWith(v.Variables.Where(x => IsSenderType(v.Type) || (x.Initializer is { } i && IsResolvedSender(i.Value))).Select(static x => x.Identifier.ValueText));
                    break;
            }
        }

        return names;
    }

    private bool IsSenderType(TypeSyntax type) => index.IsSender(file, type);

    private bool IsResolvedSender(ExpressionSyntax expression)
        => expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "GetRequiredService" or "GetService", TypeArgumentList.Arguments: [var type] } } } && IsSenderType(type);

    private bool IsSender(ExpressionSyntax receiver, HashSet<string> names) => receiver switch
    {
        IdentifierNameSyntax n => names.Contains(n.Identifier.ValueText),
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax } m => names.Contains(m.Name.Identifier.ValueText),
        PostfixUnaryExpressionSyntax p => IsSender(p.Operand, names),
        ParenthesizedExpressionSyntax p => IsSender(p.Expression, names),
        _ => IsResolvedSender(receiver),
    };

    /// <summary>A ValueTask can be awaited once. Whoever does anything else with it gets a Task, as before.</summary>
    private bool NeedsTask(InvocationExpressionSyntax call)
    {
        var outer = call.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault(c => c.WhenNotNull.Span.Contains(call.Span)) is { } conditional ? (ExpressionSyntax)conditional : call;
        return outer.Parent switch
        {
            AwaitExpressionSyntax or ExpressionStatementSyntax => false,
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: var member } => !(member is "ConfigureAwait" or "AsTask" || member.StartsWith("Returns", StringComparison.Ordinal) || member.StartsWith("Throws", StringComparison.Ordinal)),
            ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax m } => !IsHandler(m),
            ReturnStatementSyntax r when r.FirstAncestorOrSelf<SyntaxNode>(static n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MethodDeclarationSyntax) is MethodDeclarationSyntax m => !IsHandler(m),
            _ => true,
        };

        bool IsHandler(MethodDeclarationSyntax method) => method is { Identifier.ValueText: "Handle", Parent: TypeDeclarationSyntax type } && index.RolesOf(file, type).Any(static r => r.Name.EndsWith("Handler", StringComparison.Ordinal) || r.Name.EndsWith("Behavior", StringComparison.Ordinal));
    }
}
