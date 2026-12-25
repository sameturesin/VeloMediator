using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Generator
{
    internal sealed record HandlerModel(string Request, string Response, string Handler, string Kind, string Lifetime);
    internal sealed record ModuleModel(string Namespace, string Name, string FullName);
    internal sealed record Location2(string Path, int Start, int Length, int Line, int Column, int EndColumn)
    {
        public Location ToLocation() => Location.Create(Path, new(Start, Length), new(new(Line, Column), new(Line, EndColumn)));
        public static Location2? From(SyntaxNode n)
        {
            var s = n.GetLocation().GetLineSpan();
            return new(s.Path, n.SpanStart, n.Span.Length, s.StartLinePosition.Line, s.StartLinePosition.Character, s.EndLinePosition.Character);
        }
    }
    internal sealed record DiagnosticModel(string Id, string A, string B, Location2? Location);
    internal sealed record ExplicitClose(string Request, string Response, bool Applies);
    /// <param name="Kind">Request, Command or Query when C# can state the constraint on a generic method, otherwise Explicit.</param>
    internal sealed record BehaviorModel(string OpenName, string Name, string Kind, EquatableArray<ExplicitClose> Messages, bool FromModule);
    internal sealed record CompositionModel(EquatableArray<BehaviorModel> Behaviors, EquatableArray<DiagnosticModel> Diagnostics);

    [Generator]
    public sealed class MediatorGenerator : IIncrementalGenerator
    {
        private static readonly SymbolDisplayFormat F = SymbolDisplayFormat.FullyQualifiedFormat;
        private static readonly DiagnosticDescriptor ModuleNotAdded = new("VMED010", "Module is not registered",
            "Assembly references module '{0}', but AddModule<{0}>() is not called. Its messages will have no handler.", "VeloMediator", DiagnosticSeverity.Warning, true);
        private static readonly DiagnosticDescriptor InternalMessage = new("VMED011", "Behavior cannot be evaluated for an internal message",
            "Behavior '{0}' has constraints that this project cannot evaluate for the internal message '{1}'. Add [ModuleBehavior(typeof(...))] to its module.", "VeloMediator", DiagnosticSeverity.Error, true);
        private static readonly DiagnosticDescriptor NotLiteral = new("VMED012", "Behavior type must be a typeof literal",
            "AddBehavior needs an open generic typeof(...) literal, so that the generator can see the behavior{0}{1}", "VeloMediator", DiagnosticSeverity.Error, true);

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var handlers = context.SyntaxProvider.CreateSyntaxProvider(
                    static (n, _) => n is ClassDeclarationSyntax { BaseList: not null },
                    static (c, ct) => GetHandlers(c, ct))
                .SelectMany(static (h, _) => h).WithTrackingName("Handlers").Collect();

            var module = context.SyntaxProvider.ForAttributeWithMetadataName("VeloMediator.MediatorModuleAttribute",
                    static (n, _) => n is ClassDeclarationSyntax,
                    static (c, _) => new ModuleModel(c.TargetSymbol.ContainingNamespace.IsGlobalNamespace ? "" : c.TargetSymbol.ContainingNamespace.ToDisplayString(), c.TargetSymbol.Name, c.TargetSymbol.ToDisplayString(F)))
                .Collect();

            // Reads the whole compilation, so it runs on every edit; but the result has value equality and output below is cached.
            var composition = context.CompilationProvider.Combine(
                    context.SyntaxProvider.CreateSyntaxProvider(static (n, _) => IsCompositionCall(n), static (c, _) => c.Node.SyntaxTree)
                        .Collect().Select(static (t, _) => t.Distinct().ToImmutableArray()))
                .Select(static (p, ct) => GetComposition(p.Left, p.Right, ct)).WithTrackingName("Composition");

            context.RegisterSourceOutput(handlers.Combine(module).Combine(composition), static (spc, m) => EmitModule(spc, m.Left.Left, m.Left.Right, m.Right));
            context.RegisterSourceOutput(composition, static (spc, c) => EmitComposition(spc, c));
        }

        private static bool IsCompositionCall(SyntaxNode n) => n is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddBehavior" or "AddModule" or "AddMediator" } };

        private static ImmutableArray<HandlerModel> GetHandlers(GeneratorSyntaxContext c, CancellationToken ct)
        {
            if (c.SemanticModel.GetDeclaredSymbol(c.Node, ct) is not INamedTypeSymbol { IsAbstract: false, IsGenericType: false } type) return ImmutableArray<HandlerModel>.Empty;
            var result = ImmutableArray.CreateBuilder<HandlerModel>();
            foreach (var i in type.AllInterfaces)
                if (Is(i, "IRequestHandler`2"))
                {
                    var lifetime = type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "HandlerLifetimeAttribute")?.ConstructorArguments[0].Value;
                    result.Add(new(i.TypeArguments[0].ToDisplayString(F), i.TypeArguments[1].ToDisplayString(F), type.ToDisplayString(F), KindOf(i.TypeArguments[0]),
                        lifetime switch { 0 => "Singleton", 2 => "Transient", _ => "Scoped" }));
                }
            return result.ToImmutable();
        }

        private static bool Is(ITypeSymbol t, string metadataName) => t.OriginalDefinition.MetadataName == metadataName && t.ContainingNamespace is { Name: "VeloMediator", ContainingNamespace.IsGlobalNamespace: true };
        // AllInterfaces is transitive, so a project-defined ICommand : ICommand<Result> is found as well.
        private static string KindOf(ITypeSymbol t) => t.AllInterfaces.Any(i => Is(i, "ICommand`1")) ? "Command" : t.AllInterfaces.Any(i => Is(i, "IQuery`1")) ? "Query" : "Request";

        private static CompositionModel GetComposition(Compilation compilation, ImmutableArray<SyntaxTree> trees, CancellationToken ct)
        {
            var behaviors = new Dictionary<ISymbol, Location2?>(SymbolEqualityComparer.Default);
            var added = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            var diagnostics = new List<DiagnosticModel>();
            Location2? mediator = null;
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var call in tree.GetRoot(ct).DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsCompositionCall))
                {
                    if (model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol { ContainingNamespace: { Name: "VeloMediator" } } method) continue;
                    var at = Location2.From(((MemberAccessExpressionSyntax)call.Expression).Name);
                    if (method.Name == "AddMediator") mediator = at;
                    else if (method.Name == "AddModule") added.Add(method.TypeArguments[0]);
                    else if (call.ArgumentList.Arguments[0].Expression is TypeOfExpressionSyntax t && model.GetTypeInfo(t.Type, ct).Type is INamedTypeSymbol { IsUnboundGenericType: true } b) behaviors[b.OriginalDefinition] = at;
                    else diagnostics.Add(new("VMED012", "", "", at));
                }
            }

            var messages = new List<(ITypeSymbol Request, ITypeSymbol Response, bool Own)>();
            var decidedByModule = new HashSet<(string, string)>();
            foreach (var reference in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                // Cheap filter: most of a project's references are framework assemblies.
                if (!reference.Modules.Any(m => m.ReferencedAssemblies.Any(a => a.Name.StartsWith("VeloMediator", StringComparison.Ordinal)))) continue;
                var attributes = reference.GetAttributes();
                INamedTypeSymbol? module = null;
                foreach (var a in attributes)
                    if (a.AttributeClass?.Name == "MediatorManifestAttribute") module = a.ConstructorArguments[0].Value as INamedTypeSymbol;
                if (module is null) continue;
                if (mediator is not null && !added.Contains(module)) { diagnostics.Add(new("VMED010", module.ToDisplayString(), "", mediator)); }
                foreach (var a in attributes)
                {
                    if (a.AttributeClass?.Name == "ManifestRequestAttribute") messages.Add(((ITypeSymbol)a.ConstructorArguments[0].Value!, (ITypeSymbol)a.ConstructorArguments[1].Value!, false));
                    else if (a.AttributeClass?.Name == "ManifestBehaviorAttribute") decidedByModule.Add((reference.Name, ((INamedTypeSymbol)a.ConstructorArguments[0].Value!).OriginalDefinition.ToDisplayString(F)));
                }
            }

            var own = new List<(ITypeSymbol, ITypeSymbol, bool)>();
            var ownBehaviors = new List<INamedTypeSymbol>();
            Visit(compilation.Assembly.GlobalNamespace);
            void Visit(INamespaceOrTypeSymbol s)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var m in s.GetMembers())
                    if (m is INamespaceSymbol ns) Visit(ns);
                    else if (m is INamedTypeSymbol t)
                    {
                        foreach (var i in t.AllInterfaces) if (!t.IsAbstract && !t.IsGenericType && Is(i, "IRequest`1")) own.Add((t, i.TypeArguments[0], true));
                        foreach (var a in t.GetAttributes()) if (a.AttributeClass?.Name == "ModuleBehaviorAttribute" && a.ConstructorArguments[0].Value is INamedTypeSymbol b) ownBehaviors.Add(b.OriginalDefinition);
                        Visit(t);
                    }
            }

            var models = new List<BehaviorModel>();
            foreach (var pair in behaviors)
            {
                var b = (INamedTypeSymbol)pair.Key;
                var kind = ExpressibleKind(b);
                var closes = new List<ExplicitClose>();
                if (kind == "Explicit")
                    foreach (var (request, response, _) in messages.Concat(own))
                    {
                        if (compilation.IsSymbolAccessibleWithin(request, compilation.Assembly) && compilation.IsSymbolAccessibleWithin(response, compilation.Assembly))
                            closes.Add(new(request.ToDisplayString(F), response.ToDisplayString(F), Satisfies(compilation, b, request, response)));
                        // An inaccessible message is an error only when the behavior would really apply, and nobody else closes it.
                        else if (!decidedByModule.Contains((request.ContainingAssembly.Name, b.ToDisplayString(F))) )
                            diagnostics.Add(new("VMED011", b.Name, request.ToDisplayString(), pair.Value));
                    }
                models.Add(Model(b, kind, closes, false));
            }
            foreach (var b in ownBehaviors)
                if (ExpressibleKind(b) == "Explicit")
                    models.Add(Model(b, "Explicit", own.Select(o => new ExplicitClose(o.Item1.ToDisplayString(F), o.Item2.ToDisplayString(F), Satisfies(compilation, b, o.Item1, o.Item2))), true));
                else models.Add(Model(b, "None", Array.Empty<ExplicitClose>(), true));
            return new(new(models), new(diagnostics));

            static BehaviorModel Model(INamedTypeSymbol b, string kind, IEnumerable<ExplicitClose> c, bool m) =>
                new(b.ConstructUnboundGenericType().ToDisplayString(F), b.ToDisplayString(F.WithGenericsOptions(SymbolDisplayGenericsOptions.None)), kind, new(c), m);
        }

        /// <summary>Can `where TRequest : IRequest/ICommand/IQuery&lt;TResponse&gt;` on a generic method imply all of the behavior's constraints?</summary>
        private static string ExpressibleKind(INamedTypeSymbol b)
        {
            var (q, r) = (b.TypeParameters[0], b.TypeParameters[1]);
            if (Special(q) || Special(r) || r.ConstraintTypes.Length > 0) return "Explicit";
            var kind = "Request";
            foreach (var c in q.ConstraintTypes)
            {
                if (c is not INamedTypeSymbol { TypeArguments.Length: 1 } n || !SymbolEqualityComparer.Default.Equals(n.TypeArguments[0], r)) return "Explicit";
                if (Is(c, "IRequest`1")) continue;
                if (kind != "Request") return "Explicit";
                if (Is(c, "ICommand`1")) kind = "Command"; else if (Is(c, "IQuery`1")) kind = "Query"; else return "Explicit";
            }
            return kind;
            static bool Special(ITypeParameterSymbol p) => p.HasConstructorConstraint || p.HasReferenceTypeConstraint || p.HasValueTypeConstraint || p.HasUnmanagedTypeConstraint;
        }

        private static bool Satisfies(Compilation compilation, INamedTypeSymbol b, ITypeSymbol request, ITypeSymbol response)
        {
            var args = new[] { request, response };
            for (var i = 0; i < 2; i++)
            {
                var (p, a) = (b.TypeParameters[i], args[i]);
                if (p.HasReferenceTypeConstraint && !a.IsReferenceType || p.HasValueTypeConstraint && !a.IsValueType || p.HasUnmanagedTypeConstraint && !a.IsUnmanagedType) return false;
                if (p.HasConstructorConstraint && !(a.IsValueType || a is INamedTypeSymbol n && !n.IsAbstract && n.InstanceConstructors.Any(k => k.Parameters.IsEmpty && k.DeclaredAccessibility == Accessibility.Public))) return false;
                foreach (var c in p.ConstraintTypes)
                {
                    var conversion = compilation.ClassifyConversion(a, Substitute(c));
                    if (!(conversion.IsIdentity || conversion is { IsImplicit: true } and ({ IsReference: true } or { IsBoxing: true }))) return false;
                }
            }
            return true;
            ITypeSymbol Substitute(ITypeSymbol t) => t switch
            {
                ITypeParameterSymbol p => args[p.Ordinal],
                INamedTypeSymbol { IsGenericType: true } n => n.OriginalDefinition.Construct(n.TypeArguments.Select(Substitute).ToArray()),
                IArrayTypeSymbol x => compilation.CreateArrayTypeSymbol(Substitute(x.ElementType), x.Rank),
                _ => t,
            };
        }

        private static void EmitModule(SourceProductionContext spc, ImmutableArray<HandlerModel> handlers, ImmutableArray<ModuleModel> modules, CompositionModel composition)
        {
            if (modules.IsEmpty) return;
            var m = modules[0];
            var s = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
            s.Append($"[assembly: global::VeloMediator.MediatorManifest(typeof({m.FullName}))]\n");
            foreach (var h in handlers) s.Append($"[assembly: global::VeloMediator.ManifestRequest(typeof({h.Request}), typeof({h.Response}), global::VeloMediator.RequestKind.{h.Kind})]\n");
            foreach (var b in composition.Behaviors.Where(b => b.FromModule)) s.Append($"[assembly: global::VeloMediator.ManifestBehavior(typeof({b.OpenName}))]\n");
            if (m.Namespace.Length > 0) s.Append($"namespace {m.Namespace};\n");
            s.Append($"partial class {m.Name} : global::VeloMediator.IMediatorModule\n{{\n    static void global::VeloMediator.IMediatorModule.Register(global::VeloMediator.MediatorBuilder builder)\n    {{\n");
            foreach (var h in handlers) s.Append($"        builder.Add{h.Kind}<{h.Request}, {h.Response}, {h.Handler}>(global::Microsoft.Extensions.DependencyInjection.ServiceLifetime.{h.Lifetime});\n");
            s.Append("    }\n}\n");
            spc.AddSource("VeloMediator.Module.g.cs", s.ToString());
        }

        private static void EmitComposition(SourceProductionContext spc, CompositionModel c)
        {
            foreach (var d in c.Diagnostics)
                spc.ReportDiagnostic(Diagnostic.Create(d.Id switch { "VMED010" => ModuleNotAdded, "VMED011" => InternalMessage, _ => NotLiteral }, d.Location?.ToLocation(), d.A, d.B));
            var emitted = c.Behaviors.Where(b => b.Kind != "None").ToArray();
            if (emitted.Length == 0) return;
            const string V = "global::VeloMediator.";
            var s = new StringBuilder("// <auto-generated/>\n#nullable enable\n#pragma warning disable CA2255\nnamespace VeloMediator.Generated;\n\nfile static class Composition\n{\n    [global::System.Runtime.CompilerServices.ModuleInitializer]\n    internal static void Initialize()\n    {\n");
            for (var i = 0; i < emitted.Length; i++) s.Append($"        {V}BehaviorCatalog.Add(typeof({emitted[i].OpenName}), new Closer{i}());\n");
            s.Append("    }\n}\n");
            for (var i = 0; i < emitted.Length; i++)
            {
                var b = emitted[i];
                if (b.Kind != "Explicit")
                {
                    s.Append($"\nfile sealed class Closer{i} : {V}BehaviorCloser\n{{\n    public override {V}BehaviorSlot<TRequest, TResponse>? Close{b.Kind}<TRequest, TResponse>(bool singleton)\n        => new {V}BehaviorSlot<TRequest, TResponse, {b.Name}<TRequest, TResponse>>(singleton);\n}}\n");
                    continue;
                }
                s.Append($"\nfile sealed class Closer{i} : {V}ExplicitBehaviorCloser\n{{\n    public override bool TryClose(global::System.Type request, bool singleton, out object? slot)\n    {{\n        slot = null;\n");
                foreach (var m in b.Messages.Items.Distinct())
                    s.Append(m.Applies
                        ? $"        if (request == typeof({m.Request})) {{ slot = new {V}BehaviorSlot<{m.Request}, {m.Response}, {b.Name}<{m.Request}, {m.Response}>>(singleton); return true; }}\n"
                        : $"        if (request == typeof({m.Request})) return true;\n");
                s.Append("        return false;\n    }\n}\n");
            }
            spc.AddSource("VeloMediator.Composition.g.cs", s.ToString());
        }
    }
}
