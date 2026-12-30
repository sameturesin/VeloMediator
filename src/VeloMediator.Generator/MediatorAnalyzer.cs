using System.Collections.Concurrent;
using System.Collections.Generic;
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

        if (state.ModuleAttribute is { } marker && type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker)))
        {
            foreach (var (handler, attribute) in Discovery.ModuleHandlers(context.Compilation, type))
            {
                if (handler is not null)
                {
                    AddAll(Discovery.HandledBy(handler));
                    continue;
                }

                var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation();
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.NotAModuleHandler, location, (attribute.ConstructorArguments[0].Value as INamedTypeSymbol)?.Name ?? "null"));
            }
        }

        var responses = Discovery.Responses(type).ToArray();
        if (responses.Length > 1)
        {
            Report(Diagnostics.SeveralResponses, type.Name);
        }

        var kinds = Discovery.KindsOf(type).ToArray();
        if (kinds.Length > 1)
        {
            Report(Diagnostics.SeveralKinds, type.Name);
        }
        else if (kinds.Length == 1 && responses.Length <= 1 && Discovery.IsConcrete(type) && !Discovery.IsGeneric(type))
        {
            (kinds[0] == MessageKind.Notification ? state.Notifications : state.Requests).Add(type);
        }

        PolicyAnalysis.AnalyzeType(context, type);
        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false })
        {
            return;
        }

        if (Discovery.IsGenericHandler(type))
        {
            var closed = Discovery.Close(context.Compilation, type, context.CancellationToken).ToArray();
            AddAll(closed.SelectMany(Discovery.HandledBy).Where(Discovery.IsRegistered));
            if (closed.Length == 0 && !Discovery.OwnModuleHandlers(context.Compilation, context.CancellationToken).Any(h => SymbolEqualityComparer.Default.Equals(h.OriginalDefinition, type)))
            {
                Report(IsPublic(type) ? Diagnostics.GenericHandlerUnused : Diagnostics.UnusableHandler, type.Name);
            }
        }

        foreach (var handled in Discovery.HandledBy(type))
        {
            var declared = Discovery.Responses(handled.Message).ToArray();
            if (handled.Kind == MessageKind.Request && declared.Length == 1 && !SymbolEqualityComparer.Default.Equals(declared[0], handled.Response))
            {
                Report(Diagnostics.WrongResponse, type.Name, handled.Response.ToDisplayString(), handled.Message.Name, declared[0].ToDisplayString());
            }

            if (handled.Kind == MessageKind.Notification && !Discovery.IsConcrete(handled.Message) && handled.Message is not ITypeParameterSymbol)
            {
                Report(Diagnostics.NeverCalled, type.Name, handled.Message.Name);
            }
            else if (Discovery.IsUsableHandler(type) && Discovery.IsRegistered(handled))
            {
                state.Found.Add(handled);
            }
            else if (!Discovery.IsGenericHandler(type))
            {
                Report(Diagnostics.UnusableHandler, type.Name);
            }
        }

        void AddAll(IEnumerable<HandledMessage> messages)
        {
            foreach (var message in messages)
            {
                state.Found.Add(message);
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
            foreach (var handled in module.Messages)
            {
                if (!(Discovery.IsAccessible(context.Compilation, handled.Message) && Discovery.IsAccessible(context.Compilation, handled.Response))
                    && Discovery.Match(context.Compilation, behavior, handled) is not null)
                {
                    var name = behavior.IsGenericType ? $"{behavior.Name}<{new string(',', behavior.TypeParameters.Length - 1)}>" : behavior.Name;
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.BehaviorNeedsModule, argument, behavior.Name, handled.Message.Name, name, module.Module.Name));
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
        var handlers = state.Handlers.Where(static h => h.Kind != MessageKind.Notification).Select(static h => (h.Message, h.Handler)).Distinct()
            .ToLookup(static h => h.Message, static h => h.Handler, SymbolEqualityComparer.Default);
        var handled = new HashSet<ISymbol>(state.Handlers.Concat(state.ReferencedModules.SelectMany(static m => m.Messages)).Select(static h => h.Message), SymbolEqualityComparer.Default);

        if (modules.Length == 0)
        {
            foreach (var handler in state.Handlers.Select(static h => h.Handler.OriginalDefinition).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
            {
                Report(Diagnostics.HandlersWithoutModule, handler.Locations[0], handler.Name);
            }
        }
        else
        {
            // A public message of a library may be handled by another project. The application checks it below.
            var mayBeElsewhere = setup is null && context.Compilation.Options.OutputKind == OutputKind.DynamicallyLinkedLibrary;
            foreach (var message in state.Requests.Concat(state.Notifications).Where(m => !handled.Contains(m) && !(mayBeElsewhere && IsPublic(m))))
            {
                ReportNoHandler(message, message.Locations[0]);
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

        // A closed generic message has no declaration of its own, so only its use can show that a handler is missing. In a library that
        // is certain only for its internal messages.
        foreach (var sent in state.Sends.Where(s => s.Request is INamedTypeSymbol { IsGenericType: true } r && Discovery.IsConcrete(r) && !HasTypeParameter(r) && !handled.Contains(r)
            && (setup is not null || (modules.Length > 0 && !IsPublic(r)))))
        {
            ReportNoHandler((INamedTypeSymbol)sent.Request, sent.Location);
        }

        CallAnalysis.AnalyzeCompilation(context, state);
        StoredMessages.Analyze(context, state);

        void AnalyzeApplication()
        {
            if (modules.Length > 0 && !state.IsAdded(modules[0]))
            {
                Report(Diagnostics.ModuleNotAdded, setup, modules[0].Name);
            }

            foreach (var group in added.SelectMany(static m => m.Messages).Concat(state.Handlers).Where(static h => h.Kind != MessageKind.Notification)
                .GroupBy(static h => h.Message, static h => h.Handler, SymbolEqualityComparer.Default))
            {
                var all = group.Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).OrderBy(static h => h.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
                if (all.Length > 1 && all.Any(h => !SymbolEqualityComparer.Default.Equals(h.ContainingAssembly, context.Compilation.Assembly)))
                {
                    Report(Diagnostics.SeveralHandlers, setup, group.Key!.Name, Names(all));
                }
            }

            foreach (var message in added.SelectMany(m => Discovery.AllTypes(m.Module.ContainingAssembly.GlobalNamespace, context.CancellationToken)).Where(IsConcreteMessage))
            {
                if (IsPublic(message) && !handled.Contains(message))
                {
                    ReportNoHandler(message, setup);
                }
            }

            // A contracts project has no module, and it may hold messages for other applications. So only what is sent here is checked.
            foreach (var sent in state.Sends.Where(s => s.Request.ContainingAssembly is { } a && !SymbolEqualityComparer.Default.Equals(a, context.Compilation.Assembly)
                && !state.ReferencedModules.Any(m => SymbolEqualityComparer.Default.Equals(m.Module.ContainingAssembly, a))))
            {
                if (sent.Request is INamedTypeSymbol message && IsConcreteMessage(message) && !handled.Contains(message))
                {
                    ReportNoHandler(message, sent.Location);
                }
            }

            var messages = state.ReferencedModules.SelectMany(static m => m.Messages).Concat(Discovery.OwnMessages(context.Compilation, context.CancellationToken)).ToArray();
            foreach (var (behavior, location, _) in state.Behaviors)
            {
                if (messages.Length > 0 && !System.Array.Exists(messages, m => Discovery.Match(context.Compilation, behavior, m) is not null))
                {
                    Report(Diagnostics.BehaviorAppliesToNothing, location, behavior.Name);
                }
            }

            PolicyAnalysis.AnalyzeApplication(context, state, added.SelectMany(static m => m.Messages).Concat(state.Handlers), setup!);
        }

        // Nobody has to listen to a notification, so that is only a hint.
        void ReportNoHandler(INamedTypeSymbol message, Location location)
            => Report(Discovery.KindsOf(message).Contains(MessageKind.Notification) ? Diagnostics.NoListener : Diagnostics.NoHandler, location, message.IsGenericType ? message.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) : message.Name);

        void Report(DiagnosticDescriptor descriptor, Location location, params object[] arguments) => context.ReportDiagnostic(Diagnostic.Create(descriptor, location, arguments));

        static string Names(INamedTypeSymbol[] types) => string.Join(", ", types.Select(static t => t.Name));
    }

    private static bool IsConcreteMessage(INamedTypeSymbol type) => Discovery.IsConcrete(type) && !Discovery.IsGeneric(type) && Discovery.KindsOf(type).Any();

    private static bool HasTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => HasTypeParameter(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(HasTypeParameter) || (named.ContainingType is { } outer && HasTypeParameter(outer)),
        _ => false,
    };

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
    private HandledMessage[]? _handlers;
    private readonly System.Lazy<HashSet<string>> _added = new(() => Discovery.AddedModules(compilation));

    public INamedTypeSymbol ModuleAttribute { get; } = moduleAttribute;
    public ReferencedModule[] ReferencedModules => _referenced.Value;
    public ConcurrentBag<INamedTypeSymbol> Modules { get; } = [];

    /// <summary>Requests and stream queries.</summary>
    public ConcurrentBag<INamedTypeSymbol> Requests { get; } = [];
    public ConcurrentBag<INamedTypeSymbol> Notifications { get; } = [];

    /// <summary>All handlers, while they are being collected.</summary>
    public ConcurrentBag<HandledMessage> Found { get; } = [];

    /// <summary>The handlers that are registered. Only at the end of the compilation.</summary>
    public HandledMessage[] Handlers => _handlers ??= [.. Discovery.WithoutReplaced(Found)];
    public ConcurrentBag<Location> Setups { get; } = [];
    public ConcurrentBag<(INamedTypeSymbol Behavior, Location Location, bool IsSingleton)> Behaviors { get; } = [];

    /// <summary>Send, Stream and Publish calls with a known message. The sender is the message whose handler contains the call, if any.</summary>
    public ConcurrentBag<(ITypeSymbol Request, ITypeSymbol? Sender, Location Location)> Sends { get; } = [];

    /// <summary>Types registered as scoped in this project.</summary>
    public ConcurrentBag<ITypeSymbol> ScopedServices { get; } = [];

    /// <summary>A Send call whose request is only known at run time.</summary>
    public bool SendsUnknown { get; set; }

    public bool IsAdded(INamedTypeSymbol module) => _added.Value.Contains(module.Name);
}
