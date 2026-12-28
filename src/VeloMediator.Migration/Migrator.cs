using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Migration;

/// <param name="Changed">The new text of each file that is changed or added.</param>
/// <param name="Added">The files that did not exist.</param>
/// <param name="Notes">What is left for a person, in the order of the files.</param>
internal sealed record MigrationResult(IReadOnlyDictionary<string, string> Changed, IReadOnlyCollection<string> Added, IReadOnlyList<Note> Notes);

/// <summary>Rewrites a solution that is given as texts. It reads and writes no files itself.</summary>
internal static partial class Migrator
{
    /// <summary>The version of this tool, which is also that of the packages.</summary>
    public static string Version { get; } = typeof(Migrator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <param name="texts">C# files, project files, props and targets, with paths that use slashes.</param>
    /// <param name="commandsAndQueries">Turn requests into commands and queries when their names say what they are.</param>
    public static MigrationResult Run(IReadOnlyDictionary<string, string> texts, bool commandsAndQueries = false)
    {
        var projects = texts.Where(static t => t.Key.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(static t => new Project(t.Key, t.Value)).OrderByDescending(static p => p.Folder.Length).ToArray();
        var shared = texts.Where(static t => t.Key.EndsWith(".props", StringComparison.OrdinalIgnoreCase) || t.Key.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)).Select(static t => new Project(t.Key, t.Value)).ToArray();
        SourceFile[] files = [.. from t in texts
                                 where t.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                                 orderby t.Key
                                 let project = Array.Find(projects, p => t.Key.StartsWith(p.Folder, StringComparison.Ordinal))
                                 where project is not null
                                 select new SourceFile(t.Key, t.Value, project)];
        foreach (var project in projects)
        {
            project.HasGlobalUsing |= shared.Any(s => s.HasGlobalUsing && project.Folder.StartsWith(s.Folder, StringComparison.Ordinal))
                || files.Any(f => f.Project == project && f.Usings.Any(static u => !u.GlobalKeyword.IsKind(SyntaxKind.None) && SourceFile.IsPlain(u, "MediatR")));
        }

        var index = new TypeIndex(files);
        List<Note> notes = [];
        var withoutGlobalUsing = ResolveConflicts(files, index, shared, notes);
        Dictionary<string, string> changed = [];
        List<string> added = [];
        HashSet<Project> withGenerator = [];
        foreach (var group in files.GroupBy(static f => f.Project))
        {
            if (group.Any(static f => f.Root.DescendantNodes().Any(static n => n is IdentifierNameSyntax { Identifier.ValueText: "AddMediatR" })))
            {
                withGenerator.Add(group.Key);
            }

            if (group.Any(f => f.Root.DescendantNodes().OfType<ClassDeclarationSyntax>().Any(c => !c.Modifiers.Any(SyntaxKind.AbstractKeyword) && index.RolesOf(f, c).Any(static r => r.Name is "IRequestHandler" or "INotificationHandler" or "IStreamRequestHandler"))))
            {
                withGenerator.Add(group.Key);
                AddModule(group.Key, [.. group], changed, added);
            }
        }

        foreach (var file in files)
        {
            var names = new NameRewriter(file, index, commandsAndQueries);
            names.Rewrite();
            names.RewriteUsings(withoutGlobalUsing.Contains(file.Project));
            var handlers = new HandlerRewriter(file, index, names.NameOf);
            new ProcessorRewriter(file, index, names.NameOf).Rewrite(handlers);
            foreach (var type in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                handlers.Rewrite(type);
            }

            new RegistrationRewriter(file, index, projects).Rewrite();
            notes.AddRange(file.Notes.DistinctBy(static n => (n.Line, n.Text)));
            if (!file.Edits.IsEmpty)
            {
                changed[file.Path] = file.Edits.Apply();
            }
        }

        var hasCentralVersions = shared.Any(static s => s.Text.Contains("<ManagePackageVersionsCentrally>true", StringComparison.OrdinalIgnoreCase));
        foreach (var project in projects.Concat(shared))
        {
            if (withGenerator.Contains(project) || project.Text.Contains("\"MediatR", StringComparison.OrdinalIgnoreCase))
            {
                var text = ProjectRewriter.Rewrite(project.Path, project.Text, Version, withGenerator.Contains(project), withoutGlobalUsing.Contains(project), hasCentralVersions, notes);
                if (text != project.Text)
                {
                    changed[project.Path] = text;
                }
            }
        }

        foreach (var (path, text) in texts.Where(static t => t.Key.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) || t.Key.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase)))
        {
            RewriteRazor(path, text, changed, notes);
        }

        return new MigrationResult(changed, added, [.. notes.OrderBy(static n => n.Path, StringComparer.Ordinal).ThenBy(static n => n.Line)]);
    }

    /// <summary>In Razor files only the directives are changed. Their C# code is not read.</summary>
    private static void RewriteRazor(string path, string text, Dictionary<string, string> changed, List<Note> notes)
    {
        var rewritten = RazorNamespace.Replace(text, "${before}VeloMediator");
        if (rewritten != text)
        {
            changed[path] = rewritten;
        }

        var lines = rewritten.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("MediatR", StringComparison.Ordinal) || lines[i].Contains(".CreateStream(", StringComparison.Ordinal))
            {
                notes.Add(new Note(path, i + 1, "The code of Razor files is not rewritten. Change this line by hand."));
            }
        }
    }

    [GeneratedRegex(@"(?<before>^[ \t]*@(using|inject)[ \t]+)MediatR(?=[ \t]*;?[ \t]*\r?$|\.(IMediator|ISender|IPublisher)\b)", RegexOptions.Multiline | RegexOptions.ExplicitCapture)]
    private static partial Regex RazorNamespace { get; }

    /// <summary>
    /// VeloMediator has types such as ICommand and IDomainEvent, which many solutions have too. A file that uses its own one gets no using
    /// directive, and a project with such a file no global one.
    /// </summary>
    private static HashSet<Project> ResolveConflicts(SourceFile[] files, TypeIndex index, Project[] shared, List<Note> notes)
    {
        HashSet<Project> withoutGlobalUsing = [];
        foreach (var file in files.Where(static f => f.SeesMediatR))
        {
            var names = new NameRewriter(file, index, false);
            if (!names.HasConflict())
            {
                continue;
            }

            file.Qualify = true;
            if (!file.Project.HasGlobalUsing || !withoutGlobalUsing.Add(file.Project))
            {
                continue;
            }

            if (shared.FirstOrDefault(s => s.HasGlobalUsing && file.Project.Folder.StartsWith(s.Folder, StringComparison.Ordinal)) is { } from)
            {
                notes.Add(new Note(from.Path, 1, $"This file imports the namespace for all projects, but '{file.Project.Name}' has types with the same names as VeloMediator. Import it in the other projects only."));
            }
        }

        return withoutGlobalUsing;
    }

    private static void AddModule(Project project, SourceFile[] files, Dictionary<string, string> changed, List<string> added)
    {
        var types = files.SelectMany(static f => f.Root.DescendantNodes().OfType<TypeDeclarationSyntax>()).ToArray();
        if (Array.Find(types, static t => t.AttributeLists.SelectMany(static a => a.Attributes).Any(static a => a.Name.ToString() is "MediatorModule" or "VeloMediator.MediatorModule")) is { } existing)
        {
            project.Module = existing.Identifier.ValueText;
            return;
        }

        var name = project.Namespace[(project.Namespace.LastIndexOf('.') + 1)..] + "Module";
        project.Module = types.Any(t => t.Identifier.ValueText == name) ? "HandlersModule" : name;
        var path = $"{project.Folder}{project.Module}.cs";
        var newLine = files[0].NewLine;
        changed[path] = string.Join(newLine, "using VeloMediator;", "", $"namespace {project.Namespace};", "", "/// <summary>The handlers of this project. The source generator writes the rest of the class.</summary>", "[MediatorModule]", $"public sealed partial class {project.Module};", "");
        added.Add(path);
    }
}
