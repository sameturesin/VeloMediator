using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace VeloMediator.CodeFixes;

/// <summary>Fixes the problems that have one obvious solution.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MediatorCodeFixProvider)), Shared]
public sealed class MediatorCodeFixProvider : CodeFixProvider
{
    private const string InvalidModule = "VMED006";
    private const string ModuleNotAdded = "VMED011";
    private const string TokenNotPassed = "VMED017";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => [InvalidModule, ModuleNotAdded, TokenNotPassed];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        if (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false) is not { } root)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            switch (diagnostic.Id)
            {
                case InvalidModule when node.FirstAncestorOrSelf<ClassDeclarationSyntax>() is { } type && !type.Modifiers.Any(SyntaxKind.PartialKeyword):
                    Register(diagnostic, "Make the module partial", root.ReplaceNode(type, type.AddModifiers(SyntaxFactory.Token(SyntaxKind.PartialKeyword))));
                    break;

                case ModuleNotAdded when diagnostic.Properties.TryGetValue("Module", out var module) && module is not null
                    && node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call && AddModule(call, module) is { } changed:
                    Register(diagnostic, $"Add {module.Substring(module.LastIndexOf('.') + 1)}", root.ReplaceNode(call, changed));
                    break;

                case TokenNotPassed when node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call
                    && await FindToken(context.Document, call, context.CancellationToken).ConfigureAwait(false) is var (name, parameter):
                    var argument = SyntaxFactory.Argument(SyntaxFactory.IdentifierName(name));
                    if (parameter is not null)
                    {
                        argument = argument.WithNameColon(SyntaxFactory.NameColon(parameter));
                    }

                    Register(diagnostic, $"Pass '{name}'", root.ReplaceNode(call, call.AddArgumentListArguments(argument)));
                    break;
            }
        }

        void Register(Diagnostic diagnostic, string title, SyntaxNode changed)
            => context.RegisterCodeFix(CodeAction.Create(title, _ => Task.FromResult(context.Document.WithSyntaxRoot(changed)), diagnostic.Id + title), diagnostic);
    }

    /// <summary>Adds a call to the lambda of AddMediator. Any other argument is left to the user.</summary>
    private static InvocationExpressionSyntax? AddModule(InvocationExpressionSyntax call, string module)
    {
        if (call.ArgumentList.Arguments.LastOrDefault()?.Expression is not SimpleLambdaExpressionSyntax lambda)
        {
            return null;
        }

        if (lambda.Block is { } block)
        {
            var statement = SyntaxFactory.ParseStatement($"{lambda.Parameter.Identifier.ValueText}.AddModule<{module}>();\n").WithAdditionalAnnotations(Formatter.Annotation);
            return call.ReplaceNode(block, block.WithStatements(block.Statements.Insert(0, statement)));
        }

        // m => m.AddModule<A>() becomes m => m.AddModule<A>().AddModule<B>().
        if (lambda.ExpressionBody is not InvocationExpressionSyntax and not IdentifierNameSyntax)
        {
            return null;
        }

        var chain = SyntaxFactory.ParseExpression($"{lambda.ExpressionBody.WithoutTrailingTrivia()}.AddModule<{module}>()").WithTriviaFrom(lambda.ExpressionBody);
        return call.ReplaceNode(lambda.ExpressionBody, chain);
    }

    /// <summary>The token of the method around the call, and the name of the parameter when it cannot be passed by position.</summary>
    private static async Task<(string Name, string? Parameter)?> FindToken(Document document, InvocationExpressionSyntax call, CancellationToken cancellationToken)
    {
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model)
        {
            return null;
        }

        var token = model.LookupSymbols(call.SpanStart).OfType<IParameterSymbol>().FirstOrDefault(IsToken);
        if (token is null || model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return null;
        }

        // By position only when nothing before the token was left out and no argument is named.
        var expected = method.Parameters.FirstOrDefault(IsToken);
        var byPosition = expected is null || (call.ArgumentList.Arguments.Count == expected.Ordinal && call.ArgumentList.Arguments.All(static a => a.NameColon is null));
        return (token.Name, byPosition ? null : expected!.Name);

        static bool IsToken(IParameterSymbol p) => p.Type is { Name: "CancellationToken", ContainingNamespace.Name: "Threading" };
    }
}
