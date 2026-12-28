using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Migration;

/// <summary>A class that was a pre- or post-processor, and is a behavior now.</summary>
/// <param name="Interface">The old interface.</param>
/// <param name="Process">The method that stays, and that the new Handle method calls.</param>
/// <param name="Request">The type of the request.</param>
/// <param name="Response">The type of the response.</param>
/// <param name="IsOpenPre">The class gets a second type parameter, because a pre-processor does not know the response.</param>
internal sealed record Processor(GenericNameSyntax Interface, MethodDeclarationSyntax Process, string Request, string Response, bool IsOpenPre)
{
    public bool IsPre => Interface.Identifier.ValueText == "IRequestPreProcessor";
}

/// <summary>
/// Pre- and post-processors have no counterpart, but a behavior can do the same. The class keeps its method <c>Process</c> and gets a method
/// <c>Handle</c> that calls it.
/// </summary>
internal sealed class ProcessorRewriter(SourceFile file, TypeIndex index, Func<string, int, string> nameOf)
{
    private readonly Edits _edits = file.Edits;

    /// <summary>What a class would become, or null when it is no processor or a person has to decide.</summary>
    public static Processor? Read(SourceFile file, TypeIndex index, TypeDeclarationSyntax type)
    {
        var interfaces = type.BaseList?.Types.Select(static b => TypeIndex.LastName(b.Type)).OfType<GenericNameSyntax>().Where(static n => n.Identifier.ValueText is "IRequestPreProcessor" or "IRequestPostProcessor").ToArray() ?? [];
        var methods = type.Members.OfType<MethodDeclarationSyntax>().Where(static m => m.Identifier.ValueText == "Process").ToArray();
        if (interfaces.Length != 1 || methods.Length != 1 || methods[0].ExplicitInterfaceSpecifier is not null || index.Declares(interfaces[0].Identifier.ValueText, TypeIndex.ArityOf(interfaces[0])))
        {
            return null;
        }

        var arguments = interfaces[0].TypeArgumentList.Arguments;
        var request = arguments[0].ToString();
        var isParameter = type.TypeParameterList?.Parameters.Any(p => p.Identifier.ValueText == request) == true;
        if (arguments.Count == 2)
        {
            return new Processor(interfaces[0], methods[0], request, arguments[1].ToString(), false);
        }

        return isParameter
            ? type.TypeParameterList!.Parameters.Count == 1 ? new Processor(interfaces[0], methods[0], request, "TResponse", true) : null
            : index.ResponseOf(file, arguments[0]) is { } response ? new Processor(interfaces[0], methods[0], request, response, false) : null;
    }

    public void Rewrite(HandlerRewriter handlers)
    {
        foreach (var type in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            if (Read(file, index, type) is { } processor)
            {
                Rewrite(type, processor);
                handlers.RewriteConstraint(type, new Role("IPipelineBehavior", [processor.Request, processor.Response]));
            }
        }

        // Whoever names the class has to name the response too, for example a unit test.
        foreach (var use in file.Root.DescendantNodes().OfType<GenericNameSyntax>().Where(n => n.TypeArgumentList.Arguments.Count == 1 && index.OpenPreProcessors.Contains(n.Identifier.ValueText)))
        {
            var argument = use.TypeArgumentList.Arguments[0];
            if (argument is OmittedTypeArgumentSyntax)
            {
                _edits.Insert(argument.Span.End, ",");
            }
            else if (index.ResponseOf(file, argument) is { } response)
            {
                _edits.Insert(argument.Span.End, ", " + response);
            }
            else
            {
                file.Report(use, $"'{use.Identifier.ValueText}' has a second type parameter now, the response of '{argument}'.");
            }
        }
    }

    private void Rewrite(TypeDeclarationSyntax type, Processor processor)
    {
        if (processor.IsOpenPre)
        {
            _edits.Insert(type.TypeParameterList!.Parameters[0].Span.End, ", " + processor.Response);
        }

        var pipeline = $"<{processor.Request}, {processor.Response}>";
        var qualified = processor.Interface.Parent as QualifiedNameSyntax;
        _edits.ReplaceAll((qualified ?? (SyntaxNode)processor.Interface).Span, nameOf("IPipelineBehavior", 2) + pipeline);

        var parameters = processor.Process.ParameterList.Parameters;
        var (request, token) = (parameters[0].Identifier.ValueText, parameters[^1].Identifier.ValueText);
        var next = $"await next.Invoke({request}, {token})";
        var response = processor.IsPre ? "" : parameters[1].Identifier.ValueText;
        string[] lines =
        [
            $"public async ValueTask<{processor.Response}> Handle({processor.Request} {request}, {nameOf("RequestPipeline", 2)}{pipeline} next, CancellationToken {token})",
            "{",
            .. processor.IsPre
                ? (string[])[$"    await Process({request}, {token});", $"    return {next};"]
                : [$"    var {response} = {next};", $"    await Process({request}, {response}, {token});", $"    return {response};"],
            "}",
        ];
        var indentation = file.IndentationOf(processor.Process);
        _edits.Insert(processor.Process.FullSpan.End, file.NewLine + string.Concat(lines.Select(l => indentation + l + file.NewLine)));
    }
}
