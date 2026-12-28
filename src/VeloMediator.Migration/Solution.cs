using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Migration;

/// <summary>Something that the tool could not do, or that a person should look at.</summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line in the file as it was before, from 1.</param>
/// <param name="Text">What to do.</param>
internal sealed record Note(string Path, int Line, string Text);

/// <summary>One project file and what the tool needs to know about it.</summary>
internal sealed partial class Project(string path, string text)
{
    public string Path => path;

    public string Text => text;

    /// <summary>The folder with a slash at the end, or an empty text.</summary>
    public string Folder { get; } = path[..(path.LastIndexOf('/') + 1)];

    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(path);

    public string Namespace => Identifier(RootNamespace().Match(text) is { Success: true } m ? m.Groups[1].Value : Name);

    public bool HasGlobalUsing { get; set; } = GlobalUsing().IsMatch(text);

    public bool ReferencesMediatR => PackageReference().IsMatch(text);

    /// <summary>The type name of the module, once the project has one.</summary>
    public string? Module { get; set; }

    public IEnumerable<string> References => ProjectReference().Matches(text).Select(static m => System.IO.Path.GetFileNameWithoutExtension(m.Groups[1].Value.Replace('\\', '/')));

    /// <summary>What the SDK makes of a project name that is no valid namespace.</summary>
    public static string Identifier(string name)
        => string.Join('.', name.Split('.').Select(static part => InvalidCharacter().Replace(part, "_")).Select(static part => part.Length == 0 || char.IsDigit(part[0]) ? "_" + part : part));

    [GeneratedRegex(@"<RootNamespace>\s*([^<$]+?)\s*</RootNamespace>")]
    private static partial Regex RootNamespace();

    [GeneratedRegex(@"<Using\s+Include=""MediatR""")]
    private static partial Regex GlobalUsing();

    [GeneratedRegex(@"<PackageReference\s+Include=""MediatR(\.Contracts)?""", RegexOptions.IgnoreCase)]
    private static partial Regex PackageReference();

    [GeneratedRegex(@"<ProjectReference\s[^>]*Include=""([^""]+)""")]
    private static partial Regex ProjectReference();

    [GeneratedRegex(@"[^\p{L}\p{Nd}_]")]
    private static partial Regex InvalidCharacter();
}

/// <summary>One file of C# code.</summary>
internal sealed class SourceFile
{
    public SourceFile(string path, string text, Project project)
    {
        (Path, Project, Edits) = (path, project, new Edits(text));
        Root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview)).GetCompilationUnitRoot();
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Usings = [.. Root.DescendantNodes(static n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>()];
        HasOwnUsing = Usings.Any(static u => IsPlain(u, "MediatR") && u.GlobalKeyword.IsKind(SyntaxKind.None));
    }

    public string Path { get; }

    public Project Project { get; }

    public Edits Edits { get; }

    public CompilationUnitSyntax Root { get; }

    public string NewLine { get; }

    public IReadOnlyList<UsingDirectiveSyntax> Usings { get; }

    public bool HasOwnUsing { get; }

    public bool HasPipelineUsing => Usings.Any(static u => IsPlain(u, "MediatR.Pipeline"));

    /// <summary>Does the file see the types of MediatR by their short names?</summary>
    public bool SeesMediatR => HasOwnUsing || Project.HasGlobalUsing;

    /// <summary>The new names are written with their namespace, because the file uses a type of the solution that has the same name as one of them.</summary>
    public bool Qualify { get; set; }

    public List<Note> Notes { get; } = [];

    public static bool IsPlain(UsingDirectiveSyntax directive, string name)
        => directive.Alias is null && directive.StaticKeyword.IsKind(SyntaxKind.None) && directive.NamespaceOrType.ToString().Replace("global::", "", StringComparison.Ordinal) == name;

    public int LineOf(SyntaxNode node) => Root.SyntaxTree.GetLineSpan(node.Span).StartLinePosition.Line + 1;

    public void Report(SyntaxNode node, string text) => Notes.Add(new Note(Path, LineOf(node), text));

    /// <summary>The white space in front of the first token of the line that contains the node.</summary>
    public string IndentationOf(SyntaxNode node)
    {
        var text = Edits.Text;
        var start = node.SpanStart;
        while (start > 0 && text[start - 1] != '\n')
        {
            start--;
        }

        var end = start;
        while (end < text.Length && text[end] is (' ' or '\t'))
        {
            end++;
        }

        return text[start..end];
    }
}
