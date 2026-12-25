using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace VeloMediator.Generator;

/// <summary>
/// Reports wrong use of the mediator. Separate from the generator, so that a warning can be suppressed in source and generation stays cached.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MediatorAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Diagnostics.All;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(static start =>
        {
            if (start.Compilation.GetTypeByMetadataName(Discovery.ModuleAttribute) is not { } moduleAttribute)
            {
                return;
            }

            var state = new State(start.Compilation, moduleAttribute);
            start.RegisterSymbolAction(c => AnalyzeType(c, state), SymbolKind.NamedType);
            start.RegisterSyntaxNodeAction(c => AnalyzeSetup(c, state), SyntaxKind.InvocationExpression);
            start.RegisterOperationAction(c => CallAnalysis.Analyze(c, state), OperationKind.Invocation);
            start.RegisterCompilationEndAction(c => AnalyzeCompilation(c, state));
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, State state)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, state.ModuleAttribute)))
        {
            if (Discovery.IsValidModule(type))
            {
                state.Modules.Add(type);
            }
            else
            {
                Report(Diagnostics.InvalidModule, type.Name);
            }

            foreach (var (behavior, attribute) in Discovery.ModuleBehaviors(type))
            {
                if (behavior is null || !Discovery.HasSupportedShape(behavior) || !Discovery.IsAccessible(context.Compilation, behavior))
                {
                    var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation();
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedBehavior, location, behavior?.Name ?? attribute.ConstructorArguments[0].Value?.ToString() ?? "null"));
                }
            }
        }

        var responses = Discovery.Responses(type).ToArray();
        if (responses.Length > 1)
        {
            Report(Diagnostics.SeveralResponses, type.Name);
        }
        else if (responses.Length == 1 && type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsAbstract && !Discovery.IsGeneric(type))
        {
            state.Requests.Add(type);
        }

        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false })
        {
            return;
        }

        foreach (var i in Discovery.HandlerInterfaces(type))
        {
            var (request, response) = (i.TypeArguments[0], i.TypeArguments[1]);
            var declared = Discovery.Responses(request).ToArray();
            if (declared.Length == 1 && !SymbolEqualityComparer.Default.Equals(declared[0], response))
            {
                Report(Diagnostics.WrongResponse, type.Name, response.ToDisplayString(), request.Name, declared[0].ToDisplayString());
            }

            if (Discovery.IsUsableHandler(type) && Discovery.IsVisibleInAssembly(request) && Discovery.IsVisibleInAssembly(response))
            {
                state.Handlers.Add((request, type));
            }
            else
            {
                Report(Diagnostics.UnusableHandler, type.Name);
            }
        }

        void Report(DiagnosticDescriptor descriptor, params object[] arguments)
            => context.ReportDiagnostic(Diagnostic.Create(descriptor, type.Locations.FirstOrDefault(static l => l.IsInSource), arguments));
    }

    /// <summary>Checks AddMediator and AddBehavior calls.</summary>
    private static void AnalyzeSetup(SyntaxNodeAnalysisContext context, State state)
    {
        if (Discovery.LooksLikeAddMediator(context.Node))
        {
            if (Discovery.IsAddMediator(context.Node, context.SemanticModel, context.CancellationToken))
            {
                var location = ((MemberAccessExpressionSyntax)((InvocationExpressionSyntax)context.Node).Expression).Name.GetLocation();
                state.Setups.Add(location);
                foreach (var module in state.ReferencedModules.Where(m => !state.IsAdded(m.Module)))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.ModuleNotAdded, location, ImmutableDictionary<string, string?>.Empty.Add("Module", module.Module.ToDisplayString()), module.Module.Name));
                }
            }

            return;
        }

        if (!Discovery.LooksLikeAddBehavior(context.Node)
            || !Discovery.TryReadAddBehavior(context.Node, context.SemanticModel, context.CancellationToken, out var behavior, out var argument))
        {
            return;
        }

        if (behavior is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.BehaviorNotLiteral, argument));
            return;
        }

        if (!Discovery.HasSupportedShape(behavior) || !Discovery.IsAccessible(context.Compilation, behavior))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedBehavior, argument, behavior.Name));
            return;
        }

        state.Behaviors.Add((behavior, argument, IsSingleton((InvocationExpressionSyntax)context.Node, context.SemanticModel, context.CancellationToken)));
        if (Discovery.GenericMethodKind(behavior) is not null)
        {
            return;
        }

        foreach (var module in state.ReferencedModules.Where(m => state.IsAdded(m.Module) && !m.Declares(behavior)))
        {
            foreach (var handled in module.Requests)
            {
                if (!(Discovery.IsAccessible(context.Compilation, handled.Request) && Discovery.IsAccessible(context.Compilation, handled.Response))
                    && Discovery.Match(context.Compilation, behavior, handled.Request, handled.Response) is not null)
                {
                    var name = behavior.IsGenericType ? $"{behavior.Name}<{new string(',', behavior.TypeParameters.Length - 1)}>" : behavior.Name;
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.BehaviorNeedsModule, argument, behavior.Name, handled.Request.Name, name, module.Module.Name));
                    break; // One declaration covers the whole module.
                }
            }
        }
    }

    private static bool IsSingleton(InvocationExpressionSyntax call, SemanticModel model, System.Threading.CancellationToken cancellationToken)
        => call.ArgumentList.Arguments.Any(a => model.GetSymbolInfo(a.Expression, cancellationToken).Symbol is IFieldSymbol { Name: "Singleton", ContainingType.Name: "ServiceLifetime" });

    private static void AnalyzeCompilation(CompilationAnalysisContext context, State state)
    {
        var modules = state.Modules.OrderBy(static m => m.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
        foreach (var extra in modules.Skip(1))
        {
            Report(Diagnostics.SeveralModules, extra.Locations[0], extra.Name, modules[0].Name);
        }

        // An application is a project that calls AddMediator. It sees all modules, so it can check what a single module cannot.
        var setup = state.Setups.OrderBy(static l => l.SourceTree?.FilePath, System.StringComparer.Ordinal).ThenBy(static l => l.SourceSpan.Start).FirstOrDefault();
        var added = state.ReferencedModules.Where(m => state.IsAdded(m.Module)).ToArray();
        var handlers = state.Handlers.Select(static h => (h.Request, h.Handler)).Distinct().ToLookup(static h => h.Request, static h => h.Handler, SymbolEqualityComparer.Default);
        var elsewhere = state.ReferencedModules.SelectMany(static m => m.Requests).ToLookup(static h => h.Request, static h => h.Handler, SymbolEqualityComparer.Default);

        if (modules.Length == 0)
        {
            foreach (var handler in state.Handlers.Select(static h => h.Handler).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
            {
                Report(Diagnostics.HandlersWithoutModule, handler.Locations[0], handler.Name);
            }
        }
        else
        {
            foreach (var request in state.Requests.Where(r => !handlers.Contains(r) && !elsewhere.Contains(r)))
            {
                // A public request of a library may be handled by another project. The application checks it below.
                if (setup is not null || !IsPublic(request) || context.Compilation.Options.OutputKind != OutputKind.DynamicallyLinkedLibrary)
                {
                    Report(Diagnostics.NoHandler, request.Locations[0], request.Name);
                }
            }
        }

        foreach (var group in handlers)
        {
            var all = group.OrderBy(static h => h.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
            foreach (var extra in all.Skip(1))
            {
                Report(Diagnostics.SeveralHandlers, extra.Locations[0], group.Key!.Name, Names(all));
            }
        }

        if (setup is not null)
        {
            AnalyzeApplication();
        }

        CallAnalysis.AnalyzeCompilation(context, state);

        void AnalyzeApplication()
        {
            if (modules.Length > 0 && !state.IsAdded(modules[0]))
            {
                Report(Diagnostics.ModuleNotAdded, setup, modules[0].Name);
            }

            foreach (var group in added.SelectMany(static m => m.Requests).Concat(state.Handlers.Select(static h => new HandledRequest(h.Request, h.Request, h.Handler)))
                .GroupBy(static h => h.Request, static h => h.Handler, SymbolEqualityComparer.Default))
            {
                var all = group.Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).OrderBy(static h => h.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
                if (all.Length > 1 && all.Any(h => !SymbolEqualityComparer.Default.Equals(h.ContainingAssembly, context.Compilation.Assembly)))
                {
                    Report(Diagnostics.SeveralHandlers, setup, group.Key!.Name, Names(all));
                }
            }

            foreach (var request in added.SelectMany(m => Discovery.AllTypes(m.Module.ContainingAssembly.GlobalNamespace, context.CancellationToken)).Where(IsConcreteRequest))
            {
                if (IsPublic(request) && !handlers.Contains(request) && !elsewhere.Contains(request))
                {
                    Report(Diagnostics.NoHandler, setup, request.Name);
                }
            }

            // A contracts project has no module, and it may hold messages for other applications. So only what is sent here is checked.
            foreach (var sent in state.Sends.Where(s => s.Request.ContainingAssembly is { } a && !SymbolEqualityComparer.Default.Equals(a, context.Compilation.Assembly)
                && !state.ReferencedModules.Any(m => SymbolEqualityComparer.Default.Equals(m.Module.ContainingAssembly, a))))
            {
                if (sent.Request is INamedTypeSymbol request && IsConcreteRequest(request) && !handlers.Contains(request) && !elsewhere.Contains(request))
                {
                    Report(Diagnostics.NoHandler, sent.Location, request.Name);
                }
            }

            var requests = state.ReferencedModules.SelectMany(static m => m.Requests).Concat(Discovery.OwnRequests(context.Compilation, context.CancellationToken)).ToArray();
            foreach (var (behavior, location, _) in state.Behaviors)
            {
                if (requests.Length > 0 && !System.Array.Exists(requests, r => Discovery.Match(context.Compilation, behavior, r.Request, r.Response) is not null))
                {
                    Report(Diagnostics.BehaviorAppliesToNothing, location, behavior.Name);
                }
            }
        }

        void Report(DiagnosticDescriptor descriptor, Location location, params object[] arguments) => context.ReportDiagnostic(Diagnostic.Create(descriptor, location, arguments));

        static string Names(INamedTypeSymbol[] types) => string.Join(", ", types.Select(static t => t.Name));
    }

    private static bool IsConcreteRequest(INamedTypeSymbol type)
        => type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsAbstract && !Discovery.IsGeneric(type) && Discovery.Responses(type).Any();

    internal static bool IsPublic(INamedTypeSymbol type)
    {
        for (var t = type; t is not null; t = t.ContainingType)
        {
            if (t.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>What one analysis of a project has found so far. Filled by several threads.</summary>
internal sealed class State(Compilation compilation, INamedTypeSymbol moduleAttribute)
{
    private readonly System.Lazy<ReferencedModule[]> _referenced = new(() => [.. Discovery.ReferencedModules(compilation, default)]);
    private readonly System.Lazy<System.Collections.Generic.HashSet<string>> _added = new(() => Discovery.AddedModules(compilation));

    public INamedTypeSymbol ModuleAttribute { get; } = moduleAttribute;
    public ReferencedModule[] ReferencedModules => _referenced.Value;
    public ConcurrentBag<INamedTypeSymbol> Modules { get; } = [];
    public ConcurrentBag<INamedTypeSymbol> Requests { get; } = [];
    public ConcurrentBag<(ITypeSymbol Request, INamedTypeSymbol Handler)> Handlers { get; } = [];
    public ConcurrentBag<Location> Setups { get; } = [];
    public ConcurrentBag<(INamedTypeSymbol Behavior, Location Location, bool IsSingleton)> Behaviors { get; } = [];

    /// <summary>Send calls with a known request. The sender is the request whose handler contains the call, if any.</summary>
    public ConcurrentBag<(ITypeSymbol Request, ITypeSymbol? Sender, Location Location)> Sends { get; } = [];

    /// <summary>Types registered as scoped in this project.</summary>
    public ConcurrentBag<ITypeSymbol> ScopedServices { get; } = [];

    /// <summary>A Send call whose request is only known at run time.</summary>
    public bool SendsUnknown { get; set; }

    public bool IsAdded(INamedTypeSymbol module) => _added.Value.Contains(module.Name);
}
