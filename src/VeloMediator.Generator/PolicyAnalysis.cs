using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace VeloMediator.Generator;

/// <summary>
/// Checks the attributes that say how a message is treated: permissions, caching, retries. An attribute does nothing by itself, so a
/// forgotten behavior would otherwise go unnoticed, and for a permission that is a security hole.
/// </summary>
internal static class PolicyAnalysis
{
    private const string Permission = "RequirePermissionAttribute";
    private const string Cached = "CachedAttribute";
    private const string Invalidates = "InvalidatesCacheAttribute";
    private const string Resilience = "ResilienceAttribute";
    private const string Feature = "RequireFeatureAttribute";
    private const string CircuitBreaker = "CircuitBreakerAttribute";
    private const string Idempotent = "IIdempotent";

    /// <summary>Checks what can be seen at the declaration of one type.</summary>
    public static void AnalyzeType(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return;
        }

        var location = type.Locations.FirstOrDefault(static l => l.IsInSource);
        if (type.AllInterfaces.Any(static i => Discovery.Is(i, "IFailureResult`1")) && !Implements(type, "IHasFailure"))
        {
            Report(Diagnostics.FailureIsHidden);
        }

        if (Discovery.IsConcrete(type) && Implements(type, "ICommand`1") && !Has(type, Permission) && !Has(type, "AllowEveryoneAttribute"))
        {
            Report(Diagnostics.NoPermissionDeclared);
        }

        if (ToolProblem(type) is { } problem)
        {
            Report(problem);
        }

        if (Implements(type, "IDomainEvent") && Discovery.StrategyOf(type) is ("Parallel" or "Background") and var strategy)
        {
            Report(Diagnostics.EventLeavesTransaction, strategy);
        }

        if (Discovery.IsConcrete(type) && Implements(type, "IOutboxMessage") && !Has(type, "MessageNameAttribute"))
        {
            Report(Diagnostics.NoMessageName);
        }

        if (!Has(type, Cached))
        {
            return;
        }

        if (!Implements(type, "IQuery`1") || !Implements(type, "ICacheKey"))
        {
            Report(Diagnostics.CannotBeCached);
        }
        else if (UnusedInKey(type, context.CancellationToken) is { } property)
        {
            Report(Diagnostics.KeyIsIncomplete, property.Name);
        }

        void Report(DiagnosticDescriptor descriptor, params object[] more) => context.ReportDiagnostic(Diagnostic.Create(descriptor, location, [type.Name, .. more]));
    }

    /// <summary>Checks whether the behaviors of the application do what the attributes of its messages ask for.</summary>
    public static void AnalyzeApplication(CompilationAnalysisContext context, State state, IEnumerable<HandledMessage> messages, Location setup)
    {
        var honored = state.Behaviors.OrderBy(static b => b.Location.SourceTree?.FilePath, System.StringComparer.Ordinal).ThenBy(static b => b.Location.SourceSpan.Start)
            .Select(static b => (b.Behavior, b.Location, Names: Honors(b.Behavior))).Where(static b => b.Names.Length > 0).ToArray();
        var misplaced = new HashSet<Location>();
        var reported = new HashSet<(string, Location, string)>(); // a generic message is there once for each type argument
        foreach (var message in messages.GroupBy(static m => m.Message, SymbolEqualityComparer.Default).Select(static g => g.First()))
        {
            if (Implements(message.Message, Idempotent) && !IsHonored(Idempotent))
            {
                Report(Diagnostics.RepetitionNotRecognized);
            }

            // A contracts project has no analyzer of its own.
            if (!SymbolEqualityComparer.Default.Equals(message.Message.ContainingAssembly, context.Compilation.Assembly) && message.Message is INamedTypeSymbol named && ToolProblem(named) is { } problem)
            {
                Report(problem);
            }

            foreach (var name in new[] { Permission, Cached, Invalidates, Resilience, Feature, CircuitBreaker }.Where(n => Has(message.Message, n)))
            {
                if (!IsHonored(name))
                {
                    Report(name == Permission ? Diagnostics.PermissionNotChecked : Diagnostics.AttributeWithoutBehavior, name.Substring(0, name.Length - "Attribute".Length));
                }
            }

            if (!Has(message.Message, Permission) || !Has(message.Message, Cached))
            {
                continue;
            }

            foreach (var cache in honored.Where(b => b.Names.Contains(Cached) && Applies(b.Behavior)))
            {
                var later = honored.FirstOrDefault(b => b.Names.Contains(Permission) && Applies(b.Behavior) && IsLater(b.Location, cache.Location));
                if (later.Behavior is not null && misplaced.Add(cache.Location))
                {
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.CacheBeforePermission, cache.Location, cache.Behavior.Name, later.Behavior.Name));
                }
            }

            bool IsHonored(string name) => honored.Any(b => b.Names.Contains(name) && Applies(b.Behavior));

            void Report(DiagnosticDescriptor descriptor, params object[] more)
            {
                var place = message.Message.Locations.FirstOrDefault(l => l.IsInSource && context.Compilation.ContainsSyntaxTree(l.SourceTree!)) ?? setup;
                if (reported.Add((descriptor.Id, place, message.Message.Name + string.Concat(more))))
                {
                    context.ReportDiagnostic(Diagnostic.Create(descriptor, place, [message.Message.Name, .. more]));
                }
            }

            bool Applies(INamedTypeSymbol behavior) => Discovery.Match(context.Compilation, behavior, message) is not null;
        }
    }

    /// <summary>What is wrong with a message that an AI model may call.</summary>
    private static DiagnosticDescriptor? ToolProblem(INamedTypeSymbol type)
        => !Has(type, "AIToolAttribute") ? null
            : !Implements(type, "IQuery`1") ? Diagnostics.NotATool
            : Discovery.IsConcrete(type) && !Has(type, Permission) && !Has(type, "AllowEveryoneAttribute") ? Diagnostics.ToolIsOpen
            : null;

    private static string[] Honors(INamedTypeSymbol behavior)
        => [.. behavior.GetAttributes().Where(static a => a.AttributeClass is { } c && Discovery.Is(c, "HonorsAttribute") && a.ConstructorArguments.Length == 1)
            .Select(static a => a.ConstructorArguments[0].Value).OfType<INamedTypeSymbol>().Select(static t => t.MetadataName)];

    /// <summary>The order of two calls is known only when they belong to the same setup.</summary>
    private static bool IsLater(Location later, Location earlier)
        => later.SourceSpan.Start > earlier.SourceSpan.Start && SetupOf(later) is { } setup && setup == SetupOf(earlier);

    private static SyntaxNode? SetupOf(Location location)
        => location.SourceTree?.GetRoot().FindNode(location.SourceSpan).Ancestors()
            .FirstOrDefault(static n => Discovery.LooksLikeAddMediator(n) || n is MemberDeclarationSyntax or LocalFunctionStatementSyntax);

    private static bool Implements(ITypeSymbol type, string name) => type.AllInterfaces.Any(i => Discovery.Is(i, name));

    /// <summary>Only a permission is inherited. A derived message that forgets to repeat it must not become open to everyone.</summary>
    private static bool Has(ITypeSymbol type, string attribute)
    {
        for (var t = type; t is not null; t = attribute == Permission ? t.BaseType : null)
        {
            if (t.GetAttributes().Any(a => a.AttributeClass is { } c && Discovery.Is(c, attribute)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A property that holds data of the query, but does not occur in its cache key.</summary>
    private static IPropertySymbol? UnusedInKey(INamedTypeSymbol type, System.Threading.CancellationToken cancellationToken)
    {
        var key = type.GetMembers().OfType<IPropertySymbol>().FirstOrDefault(static p => p.Name == "CacheKey" || p.ExplicitInterfaceImplementations.Any(static e => e.Name == "CacheKey"));
        if (key?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is not { } syntax)
        {
            return null;
        }

        var nodes = syntax.DescendantNodes().ToArray();
        if (nodes.Any(static n => n is ThisExpressionSyntax || (n is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: not "nameof" } })))
        {
            return null; // Another method builds the key.
        }

        var used = new HashSet<string>(nodes.OfType<IdentifierNameSyntax>().Select(static n => n.Identifier.ValueText));
        return type.GetMembers().OfType<IPropertySymbol>().FirstOrDefault(p => p is { IsStatic: false, DeclaredAccessibility: Accessibility.Public }
            && !SymbolEqualityComparer.Default.Equals(p, key) && !used.Contains(p.Name)
            && type.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p)));
    }
}
