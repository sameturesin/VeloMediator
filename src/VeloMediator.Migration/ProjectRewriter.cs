using System.Text.RegularExpressions;

namespace VeloMediator.Migration;

/// <summary>Changes project files as text, so that their formatting stays.</summary>
internal static partial class ProjectRewriter
{
    public static string Rewrite(string path, string text, string version, bool needsGenerator, bool removeGlobalUsing, bool hasCentralVersions, List<Note> notes)
    {
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var hasMain = Package().IsMatch(text);
        text = Extension().Replace(text, "");
        text = Package().Replace(text, m => $"{m.Groups[1].Value}VeloMediator{m.Groups[2].Value}");
        text = Contracts().Replace(text, m => needsGenerator && !hasMain ? $"{m.Groups[1].Value}VeloMediator{m.Groups[2].Value}" : $"{m.Groups[1].Value}VeloMediator.Abstractions{m.Groups[2].Value}");
        text = Version().Replace(text, $"${{1}}{version}${{2}}");
        text = removeGlobalUsing ? UsingLine().Replace(text, "") : Using().Replace(text, "${1}VeloMediator${2}");
        if (needsGenerator && !Reference().IsMatch(text) && path.EndsWith("proj", StringComparison.Ordinal))
        {
            // A generator does not reach a project through another one.
            text = text.Replace("</Project>", $"  <ItemGroup>{newLine}    <PackageReference Include=\"VeloMediator\"{(hasCentralVersions ? "" : $" Version=\"{version}\"")} />{newLine}  </ItemGroup>{newLine}</Project>", StringComparison.Ordinal);
        }

        foreach (Match framework in Framework().Matches(text))
        {
            if (framework.Groups[1].Value.Split(';').FirstOrDefault(static f => !Supported().IsMatch(f.Trim())) is { } old)
            {
                notes.Add(new Note(path, text[..framework.Index].Count(static c => c == '\n') + 1, $"VeloMediator needs .NET 10 or later, and this project is for '{old.Trim()}'."));
            }
        }

        return text;
    }

    [GeneratedRegex(@"(<Package(?:Reference|Version)\s+(?:Include|Update)="")MediatR("")", RegexOptions.IgnoreCase)]
    private static partial Regex Package();

    [GeneratedRegex(@"(<Package(?:Reference|Version)\s+(?:Include|Update)="")MediatR\.Contracts("")", RegexOptions.IgnoreCase)]
    private static partial Regex Contracts();

    [GeneratedRegex(@"[ \t]*<Package(?:Reference|Version)\s+Include=""MediatR\.Extensions\.Microsoft\.DependencyInjection""[^>]*/>\r?\n?", RegexOptions.IgnoreCase)]
    private static partial Regex Extension();

    [GeneratedRegex(@"(<Package(?:Reference|Version)\s+(?:Include|Update)=""VeloMediator(?:\.Abstractions)?""[^>]*?\sVersion(?:Override)?="")[^""]*("")")]
    private static partial Regex Version();

    [GeneratedRegex(@"<PackageReference\s+Include=""VeloMediator""")]
    private static partial Regex Reference();

    [GeneratedRegex(@"(<Using\s+Include="")MediatR("")")]
    private static partial Regex Using();

    [GeneratedRegex(@"[ \t]*<Using\s+Include=""MediatR""[^>]*/>\r?\n?")]
    private static partial Regex UsingLine();

    [GeneratedRegex(@"<TargetFrameworks?>([^<$]+)</TargetFrameworks?>")]
    private static partial Regex Framework();

    [GeneratedRegex(@"^net(\d{2,})\.\d")]
    private static partial Regex Supported();
}
