using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace VeloMediator.Migration;

/// <summary>Changes the <c>Handle</c> methods of handlers and behaviors: the return type, what is returned, and how the next step is called.</summary>
internal sealed class HandlerRewriter(SourceFile file, TypeIndex index, Func<string, int, string> nameOf)
{
    private static readonly string[] s_handlers = ["IRequestHandler", "INotificationHandler", "IPipelineBehavior", "IStreamPipelineBehavior"];

    private readonly Edits _edits = file.Edits;

    public void Rewrite(TypeDeclarationSyntax type)
    {
        var roles = index.RolesOf(file, type);
        foreach (var behavior in roles.Where(static r => r.Name is "IPipelineBehavior" or "IStreamPipelineBehavior"))
        {
            RewriteConstraint(type, behavior);
        }

        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(static m => m.Identifier.ValueText == "Handle" && m.ParameterList.Parameters.Count is 2 or 3))
        {
            if (RoleOf(method, roles) is { } role)
            {
                Rewrite(method, role);
            }
        }
    }

    private static Role? RoleOf(MethodDeclarationSyntax method, IReadOnlyList<Role> roles)
    {
        var parameters = method.ParameterList.Parameters;
        var isBehavior = parameters.Count == 3;
        var fitting = roles.Where(r => s_handlers.Contains(r.Name) && r.Name.EndsWith("Behavior", StringComparison.Ordinal) == isBehavior).ToArray();
        return Array.Find(fitting, r => Normalize(r.Arguments[0]) == Normalize(parameters[0].Type?.ToString() ?? "")) ?? (fitting.Length == 1 ? fitting[0] : null);

        // The interface may name a type in full and the method may not.
        static string Normalize(string type) => string.Concat(type.Where(static c => !char.IsWhiteSpace(c))) is var text && text.Contains('<', StringComparison.Ordinal) ? text : text[(text.LastIndexOf('.') + 1)..];
    }

    private void Rewrite(MethodDeclarationSyntax method, Role role)
    {
        if (role.Name.EndsWith("Behavior", StringComparison.Ordinal))
        {
            RewriteNext(method, role);
        }

        if (role.Name == "IStreamPipelineBehavior" || TypeIndex.LastName(method.ReturnType) is not { Identifier.ValueText: "Task" } task)
        {
            return;
        }

        var returnsUnit = role is { Name: "IRequestHandler", Arguments.Length: 1 };
        var result = returnsUnit ? nameOf("Unit", 0) : task is GenericNameSyntax generic ? _edits.Apply(generic.TypeArgumentList.Arguments[0].Span) : null;
        _edits.ReplaceAll(task.Span, result is null ? "ValueTask" : $"ValueTask<{result}>");

        if (method.Modifiers.Any(SyntaxKind.AsyncKeyword))
        {
            if (returnsUnit)
            {
                ReturnUnit(method);
            }

            return;
        }

        ExpressionSyntax[] returned = method.ExpressionBody is { } arrow ? [arrow.Expression] : [.. ReturnsOf(method).Select(static r => r.Expression).OfType<ExpressionSyntax>()];
        if (returnsUnit && !returned.SelectMany(Leaves).All(static e => IsFactory(e) || e is ThrowExpressionSyntax))
        {
            _edits.Insert(method.ReturnType.SpanStart, "async ");
            ReturnUnit(method);
            return;
        }

        foreach (var expression in returned.SelectMany(Leaves))
        {
            ReturnValueTask(expression, result);
        }
    }

    /// <summary>The expressions that one return statement can choose from.</summary>
    private static IEnumerable<ExpressionSyntax> Leaves(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedExpressionSyntax p => Leaves(p.Expression),
        ConditionalExpressionSyntax c => Leaves(c.WhenTrue).Concat(Leaves(c.WhenFalse)),
        SwitchExpressionSyntax s => s.Arms.SelectMany(static a => Leaves(a.Expression)),
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } b => Leaves(b.Left).Concat(Leaves(b.Right)),
        _ => [expression],
    };

    /// <summary>Task.FromResult, Task.CompletedTask, Unit.Task and the like. The same members exist on ValueTask.</summary>
    private static bool IsFactory(ExpressionSyntax expression)
        => (expression is InvocationExpressionSyntax call ? call.Expression : expression) is MemberAccessExpressionSyntax { Name.Identifier.ValueText: var member } access
            && ((LastNameOf(access.Expression) == "Task" && member is "FromResult" or "CompletedTask" or "FromException" or "FromCanceled") || (LastNameOf(access.Expression) == "Unit" && member == "Task"));

    private static string? LastNameOf(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax n => n.Identifier.ValueText,
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        _ => null,
    };

    private void ReturnValueTask(ExpressionSyntax expression, string? result)
    {
        if (IsFactory(expression))
        {
            var access = (MemberAccessExpressionSyntax)(expression is InvocationExpressionSyntax call ? call.Expression : expression);
            if (access.Name.Identifier.ValueText is "CompletedTask" or "Task" && result is not null)
            {
                _edits.ReplaceAll(expression.Span, $"ValueTask.FromResult({nameOf("Unit", 0)}.Value)");
                return;
            }

            _edits.Replace(access.Expression.Span, "ValueTask");
            if (access.Name is IdentifierNameSyntax { Identifier.ValueText: "FromException" or "FromCanceled" } && result is not null)
            {
                _edits.Insert(access.Name.Span.End, $"<{result}>");
            }
        }
        else if (expression is not (ThrowExpressionSyntax or LiteralExpressionSyntax or DefaultExpressionSyntax or ImplicitObjectCreationExpressionSyntax) && !ReturnsValueTask(expression))
        {
            _edits.Insert(expression.SpanStart, result is null ? "new ValueTask(" : $"new ValueTask<{result}>(");
            _edits.Insert(expression.Span.End, ")");
        }
    }

    /// <summary>A call that returns a ValueTask after the migration.</summary>
    private static bool ReturnsValueTask(ExpressionSyntax expression) => expression is InvocationExpressionSyntax call && (call.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText is "Handle" or "Send" or "Publish" || IsNext(call),
        _ => IsNext(call),
    });

    private static bool IsNext(InvocationExpressionSyntax call)
        => call.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { ParameterList.Parameters: { Count: 3 } parameters } && IsNext(call, parameters[1].Identifier.ValueText);

    private static bool IsNext(InvocationExpressionSyntax call, string next) => call.Expression switch
    {
        IdentifierNameSyntax n => n.Identifier.ValueText == next,
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Invoke", Expression: IdentifierNameSyntax n } => n.Identifier.ValueText == next,
        _ => false,
    };

    private static IEnumerable<ReturnStatementSyntax> ReturnsOf(MethodDeclarationSyntax method)
        => method.DescendantNodes(static n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).OfType<ReturnStatementSyntax>();

    /// <summary>For a method that is asynchronous now or was before, and returned nothing.</summary>
    private void ReturnUnit(MethodDeclarationSyntax method)
    {
        var unit = $"return {nameOf("Unit", 0)}.Value;";
        var indentation = file.IndentationOf(method);
        if (method.ExpressionBody is { } arrow)
        {
            var await = arrow.Expression is AwaitExpressionSyntax ? "" : "await ";
            _edits.Replace(TextSpan.FromBounds(arrow.GetFirstToken().GetPreviousToken().Span.End, arrow.Expression.SpanStart), $"{file.NewLine}{indentation}{{{file.NewLine}{indentation}    {await}");
            _edits.Insert(method.SemicolonToken.Span.End, $"{file.NewLine}{indentation}    {unit}{file.NewLine}{indentation}}}");
            return;
        }

        foreach (var statement in ReturnsOf(method))
        {
            if (statement.Expression is not { } expression)
            {
                _edits.Replace(statement.Span, unit);
                continue;
            }

            var isAlone = statement.Parent is BlockSyntax or SwitchSectionSyntax;
            _edits.Replace(TextSpan.FromBounds(statement.SpanStart, expression.SpanStart), isAlone ? "await " : "{ await ");
            _edits.Insert(statement.Span.End, isAlone ? $"{file.NewLine}{file.IndentationOf(statement)}{unit}" : $" {unit} }}");
        }

        if (method.Body is not { } body || body.Statements.LastOrDefault() is ReturnStatementSyntax or ThrowStatementSyntax)
        {
            return;
        }

        var isOneLine = file.LineOf(body) == file.Root.SyntaxTree.GetLineSpan(body.Span).EndLinePosition.Line + 1;
        var end = body.CloseBraceToken.SpanStart;
        if (isOneLine)
        {
            _edits.Insert(end, body.CloseBraceToken.GetPreviousToken().TrailingTrivia.Count > 0 ? $"{unit} " : $" {unit} ");
        }
        else
        {
            _edits.Insert(end, $"    {unit}{file.NewLine}{indentation}");
        }
    }

    private void RewriteNext(MethodDeclarationSyntax method, Role role)
    {
        var parameters = method.ParameterList.Parameters;
        if (parameters[1].Type is not { } type || TypeIndex.LastName(type) is not { Identifier.ValueText: "RequestHandlerDelegate" or "StreamHandlerDelegate" } name)
        {
            return;
        }

        var pipeline = nameOf(name.Identifier.ValueText == "RequestHandlerDelegate" ? "RequestPipeline" : "StreamPipeline", 2);
        _edits.ReplaceAll(type.Span, $"{pipeline}<{role.Arguments[0]}, {role.Arguments[1]}>");

        var next = parameters[1].Identifier.ValueText;
        foreach (var use in method.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.ValueText == next && n.Parent is not (NameColonSyntax or MemberAccessExpressionSyntax { Expression: not IdentifierNameSyntax })))
        {
            var call = use.Parent as InvocationExpressionSyntax ?? use.Parent?.Parent as InvocationExpressionSyntax;
            if (call is null || !IsNext(call, next))
            {
                file.Report(use, $"'{next}' is a value of type {pipeline} now. Call {next}.Invoke({parameters[0].Identifier.ValueText}, {parameters[2].Identifier.ValueText}) here.");
                continue;
            }

            var token = call.ArgumentList.Arguments.Count == 1 ? _edits.Apply(call.ArgumentList.Arguments[0].Expression.Span) : parameters[2].Identifier.ValueText;

            // A function around the call, for example one that is given to Polly, still has to return a Task.
            var isInFunction = call.Parent is AnonymousFunctionExpressionSyntax or ReturnStatementSyntax && call.Ancestors().TakeWhile(a => a != method).Any(static a => a is AnonymousFunctionExpressionSyntax { AsyncKeyword.RawKind: 0 });
            var asTask = isInFunction && role.Name == "IPipelineBehavior" ? ".AsTask()" : "";
            _edits.ReplaceAll(TextSpan.FromBounds(use.Span.End, call.Span.End), $".Invoke({parameters[0].Identifier.ValueText}, {token}){asTask}");
        }
    }

    /// <summary>VeloMediator chooses the messages of a behavior by its constraint, so there must be one.</summary>
    public void RewriteConstraint(TypeDeclarationSyntax type, Role behavior)
    {
        var request = behavior.Arguments[0];
        if (type.TypeParameterList?.Parameters.Any(p => p.Identifier.ValueText == request) != true)
        {
            return; // for one message only
        }

        var needed = $"{nameOf(behavior.Name == "IPipelineBehavior" ? "IRequest" : "IStreamQuery", 1)}<{behavior.Arguments[1]}>";
        var clause = type.ConstraintClauses.FirstOrDefault(c => c.Name.Identifier.ValueText == request);
        if (clause is null)
        {
            var last = (SyntaxNode?)type.ConstraintClauses.FirstOrDefault() ?? type.BaseList;
            var (position, text) = type.ConstraintClauses.Count > 0 ? (last!.SpanStart, $"where {request} : {needed}{file.NewLine}{file.IndentationOf(type)}    ") : (last!.Span.End, $"{file.NewLine}{file.IndentationOf(type)}    where {request} : {needed}");
            _edits.Insert(position, text);
            return;
        }

        foreach (var constraint in clause.Constraints.OfType<TypeConstraintSyntax>())
        {
            if (constraint.Type is IdentifierNameSyntax { Identifier.ValueText: "notnull" or "IBaseRequest" })
            {
                _edits.ReplaceAll(constraint.Span, needed);
                return;
            }

            if (index.RolesOf(file, constraint.Type).Any(static r => r.Name is "IRequest" or "IStreamRequest"))
            {
                return;
            }
        }

        if (clause.Constraints.FirstOrDefault(static c => c is ConstructorConstraintSyntax) is { } constructor)
        {
            _edits.Insert(constructor.SpanStart, $"{needed}, ");
        }
        else
        {
            _edits.Insert(clause.Constraints[^1].Span.End, $", {needed}");
        }
    }
}
