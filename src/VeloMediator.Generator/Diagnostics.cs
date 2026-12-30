using System.Collections.Immutable;
using System.Resources;
using Microsoft.CodeAnalysis;

namespace VeloMediator.Generator;

/// <summary>All diagnostics. A code is permanent: it is never reused for another problem.</summary>
internal static class Diagnostics
{
    private static readonly ResourceManager Resources = new("VeloMediator.Generator.Resources", typeof(Diagnostics).Assembly);

#pragma warning disable RS2008 // Release tracking is in AnalyzerReleases.*.md; the analyzer cannot follow the ids through Create().
    public static readonly DiagnosticDescriptor NoHandler = Create("VMED001", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor SeveralHandlers = Create("VMED002", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor WrongResponse = Create("VMED003", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor SeveralResponses = Create("VMED004", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor UnusableHandler = Create("VMED005", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor InvalidModule = Create("VMED006", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor SeveralModules = Create("VMED007", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor BehaviorNotLiteral = Create("VMED008", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor UnsupportedBehavior = Create("VMED009", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor HandlersWithoutModule = Create("VMED010", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor ModuleNotAdded = Create("VMED011", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor BehaviorAppliesToNothing = Create("VMED012", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor NotARequest = Create("VMED013", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor SingletonUsesScoped = Create("VMED014", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor SendInHandler = Create("VMED015", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor SendCircle = Create("VMED016", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor TokenNotPassed = Create("VMED017", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor QueryChangesData = Create("VMED018", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor NeverSent = Create("VMED019", DiagnosticSeverity.Info, atEnd: true);
    public static readonly DiagnosticDescriptor BehaviorNeedsModule = Create("VMED020", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor NotANotification = Create("VMED021", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor NoListener = Create("VMED022", DiagnosticSeverity.Info, atEnd: true);
    public static readonly DiagnosticDescriptor NeverCalled = Create("VMED023", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor SeveralKinds = Create("VMED024", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor PermissionNotChecked = Create("VMED025", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor AttributeWithoutBehavior = Create("VMED026", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor CannotBeCached = Create("VMED027", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor KeyIsIncomplete = Create("VMED028", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor CacheBeforePermission = Create("VMED029", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor NoPermissionDeclared = Create("VMED030", DiagnosticSeverity.Warning, isEnabled: false);
    public static readonly DiagnosticDescriptor FailureIsHidden = Create("VMED031", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor EventLeavesTransaction = Create("VMED032", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor NoMessageName = Create("VMED033", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor OutboxIsSkipped = Create("VMED034", DiagnosticSeverity.Warning);
    public static readonly DiagnosticDescriptor RepetitionNotRecognized = Create("VMED035", DiagnosticSeverity.Error, atEnd: true);
    public static readonly DiagnosticDescriptor NotAModuleHandler = Create("VMED036", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor GenericHandlerUnused = Create("VMED037", DiagnosticSeverity.Info);
    public static readonly DiagnosticDescriptor StoredMessageChanged = Create("VMED038", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor StoredMessageNotRecorded = Create("VMED039", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor StoredMessageGone = Create("VMED040", DiagnosticSeverity.Warning, atEnd: true);
    public static readonly DiagnosticDescriptor NotATool = Create("VMED041", DiagnosticSeverity.Error);
    public static readonly DiagnosticDescriptor ToolIsOpen = Create("VMED042", DiagnosticSeverity.Error);
#pragma warning restore RS2008

    public static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        NoHandler, SeveralHandlers, WrongResponse, SeveralResponses, UnusableHandler, InvalidModule, SeveralModules, BehaviorNotLiteral, UnsupportedBehavior,
        HandlersWithoutModule, ModuleNotAdded, BehaviorAppliesToNothing, NotARequest, SingletonUsesScoped, SendInHandler, SendCircle, TokenNotPassed,
        QueryChangesData, NeverSent, BehaviorNeedsModule, NotANotification, NoListener, NeverCalled, SeveralKinds,
        PermissionNotChecked, AttributeWithoutBehavior, CannotBeCached, KeyIsIncomplete, CacheBeforePermission, NoPermissionDeclared, FailureIsHidden,
        EventLeavesTransaction, NoMessageName, OutboxIsSkipped, RepetitionNotRecognized, NotAModuleHandler, GenericHandlerUnused,
        StoredMessageChanged, StoredMessageNotRecorded, StoredMessageGone, NotATool, ToolIsOpen,
    ];

    private static DiagnosticDescriptor Create(string id, DiagnosticSeverity severity, bool atEnd = false, bool isEnabled = true) => new(
        id,
        Text(id + "_Title"),
        Text(id + "_Message"),
        "VeloMediator",
        severity,
        isEnabledByDefault: isEnabled,
        helpLinkUri: $"https://github.com/sameturesin/VeloMediator/blob/main/docs/diagnostics/{id}.md",
        customTags: atEnd ? [WellKnownDiagnosticTags.CompilationEnd] : []);

    /// <summary>A part of the message of VMED038, in the language of the build.</summary>
    public static LocalizableString Reason(string kind, params string[] arguments) => new LocalizableResourceString("VMED038_" + kind, Resources, typeof(Diagnostics), arguments);

    private static LocalizableResourceString Text(string name) => new(name, Resources, typeof(Diagnostics));
}
