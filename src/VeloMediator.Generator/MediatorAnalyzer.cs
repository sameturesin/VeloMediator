using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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

            var state = new State(moduleAttribute);
            start.RegisterSymbolAction(c => AnalyzeType(c, state), SymbolKind.NamedType);
            start.RegisterSyntaxNodeAction(AnalyzeCall, SyntaxKind.InvocationExpression);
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

    private static void AnalyzeCall(SyntaxNodeAnalysisContext context)
    {
        if (!Discovery.LooksLikeAddBehavior(context.Node)
            || !Discovery.TryReadAddBehavior(context.Node, context.SemanticModel, context.CancellationToken, out var behavior, out var location))
        {
            return;
        }

        if (behavior is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.BehaviorNotLiteral, location));
        }
        else if (!Discovery.HasSupportedShape(behavior) || !Discovery.IsVisibleInAssembly(behavior))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedBehavior, location, behavior.Name));
        }
    }

    private static void AnalyzeCompilation(CompilationAnalysisContext context, State state)
    {
        var modules = state.Modules.OrderBy(static m => m.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
        foreach (var extra in modules.Skip(1))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.SeveralModules, extra.Locations[0], extra.Name, modules[0].Name));
        }

        // A project without a module only declares messages; their handlers are elsewhere.
        if (modules.Length == 0)
        {
            return;
        }

        var handlers = state.Handlers.ToLookup(static h => h.Request, static h => h.Handler, SymbolEqualityComparer.Default);
        foreach (var request in state.Requests)
        {
            if (!handlers.Contains(request))
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.NoHandler, request.Locations[0], request.Name));
            }
        }

        foreach (var group in handlers)
        {
            var all = group.Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).OrderBy(static h => h.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
            foreach (var extra in all.Skip(1))
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.SeveralHandlers, extra.Locations[0], group.Key!.Name, string.Join(", ", all.Select(static h => h.Name))));
            }
        }
    }

    private sealed class State(INamedTypeSymbol moduleAttribute)
    {
        public INamedTypeSymbol ModuleAttribute { get; } = moduleAttribute;
        public ConcurrentBag<INamedTypeSymbol> Modules { get; } = [];
        public ConcurrentBag<INamedTypeSymbol> Requests { get; } = [];
        public ConcurrentBag<(ITypeSymbol Request, INamedTypeSymbol Handler)> Handlers { get; } = [];
    }
}
