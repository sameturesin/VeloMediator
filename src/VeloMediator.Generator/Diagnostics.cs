using System.Collections.Immutable;
using System.Resources;
using Microsoft.CodeAnalysis;

namespace VeloMediator.Generator;

/// <summary>All diagnostics. A code is permanent: it is never reused for another problem.</summary>
internal static class Diagnostics
{
    private static readonly ResourceManager Resources = new("VeloMediator.Generator.Resources", typeof(Diagnostics).Assembly);

#pragma warning disable RS2008 // Release tracking is in AnalyzerReleases.*.md; the analyzer cannot follow the ids through Error().
    public static readonly DiagnosticDescriptor NoHandler = Error("VMED001", atEnd: true);
    public static readonly DiagnosticDescriptor SeveralHandlers = Error("VMED002", atEnd: true);
    public static readonly DiagnosticDescriptor WrongResponse = Error("VMED003");
    public static readonly DiagnosticDescriptor SeveralResponses = Error("VMED004");
    public static readonly DiagnosticDescriptor UnusableHandler = Error("VMED005");
    public static readonly DiagnosticDescriptor InvalidModule = Error("VMED006");
    public static readonly DiagnosticDescriptor SeveralModules = Error("VMED007", atEnd: true);
    public static readonly DiagnosticDescriptor BehaviorNotLiteral = Error("VMED008");
    public static readonly DiagnosticDescriptor UnsupportedBehavior = Error("VMED009");
#pragma warning restore RS2008

    public static ImmutableArray<DiagnosticDescriptor> All { get; } =
        [NoHandler, SeveralHandlers, WrongResponse, SeveralResponses, UnusableHandler, InvalidModule, SeveralModules, BehaviorNotLiteral, UnsupportedBehavior];

    private static DiagnosticDescriptor Error(string id, bool atEnd = false) => new(
        id,
        Text(id + "_Title"),
        Text(id + "_Message"),
        "VeloMediator",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: $"https://github.com/sameturesin/VeloMediator/blob/main/docs/diagnostics/{id}.md",
        customTags: atEnd ? [WellKnownDiagnosticTags.CompilationEnd] : []);

    private static LocalizableResourceString Text(string name) => new(name, Resources, typeof(Diagnostics));
}
