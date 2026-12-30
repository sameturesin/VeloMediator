using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace VeloMediator.Generator;

/// <summary>Checks what handlers, behaviors and senders do: the rules about calls, not about declarations.</summary>
internal static class CallAnalysis
{
    public static void Analyze(OperationAnalysisContext context, State state)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        var type = EnclosingType(context.ContainingSymbol, static t => Discovery.HandledBy(t).Any() || Discovery.IsBehavior(t));
        if (method.Name is "Send" or "Stream" && Implements(method.ContainingType, "ISender"))
        {
            AnalyzeSend(context, state, call, type);
        }
        else if (method.Name == "Publish" && Implements(method.ContainingType, "IPublisher"))
        {
            AnalyzePublish(context, state, call, type);
        }
        else if (method.Name is "AddScoped" or "AddDbContext")
        {
            ReadScopedService(state, call);
        }

        if (type is null)
        {
            return;
        }

        if (IsNotCancellable(context.Compilation, context.ContainingSymbol, call))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.TokenNotPassed, NameLocation(call), method.Name));
        }

        if (method.Name is "SaveChanges" or "SaveChangesAsync"
            || (method.Name is "ExecuteUpdate" or "ExecuteUpdateAsync" or "ExecuteDelete" or "ExecuteDeleteAsync"
                && method.ContainingNamespace?.ToDisplayString().StartsWith("Microsoft.EntityFrameworkCore", System.StringComparison.Ordinal) == true))
        {
            var requests = HandledBy(type, context.ContainingSymbol);
            if (requests.Length > 0 && requests.All(Discovery.IsQuery))
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.QueryChangesData, NameLocation(call), requests[0].Name, method.Name));
            }
        }
    }

    public static void AnalyzeCompilation(CompilationAnalysisContext context, State state)
    {
        var scoped = new HashSet<ITypeSymbol>(state.ScopedServices, SymbolEqualityComparer.Default);
        var singletons = state.Handlers.Select(static h => h.Handler).Where(IsSingletonHandler)
            .Concat(state.Behaviors.Where(static b => b.IsSingleton).Select(static b => b.Behavior));
        foreach (var type in singletons.GroupBy(static t => t.OriginalDefinition, SymbolEqualityComparer.Default).Select(static g => g.First()))
        {
            var dependency = type.InstanceConstructors.Where(static c => c.DeclaredAccessibility == Accessibility.Public)
                .SelectMany(static c => c.Parameters)
                .FirstOrDefault(p => scoped.Contains(p.Type) || scoped.Contains(p.Type.OriginalDefinition) || IsDbContext(p.Type));
            if (dependency is not null)
            {
                var location = type.Locations.FirstOrDefault(static l => l.IsInSource) ?? state.Behaviors.First(b => SymbolEqualityComparer.Default.Equals(b.Behavior, type)).Location;
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.SingletonUsesScoped, location, type.Name, dependency.Type.Name));
            }
        }

        ReportCircles(context, state);

        if (state.SendsUnknown || state.Modules.IsEmpty)
        {
            return;
        }

        var sent = new HashSet<ITypeSymbol>(state.Sends.Select(static s => s.Request), SymbolEqualityComparer.Default);
        var isLibrary = context.Compilation.Options.OutputKind == OutputKind.DynamicallyLinkedLibrary;
        var handled = new HashSet<ITypeSymbol>(state.Handlers.Select(static h => h.Message), SymbolEqualityComparer.Default);
        foreach (var request in state.Requests.Where(r => handled.Contains(r) && !sent.Contains(r) && !(isLibrary && MediatorAnalyzer.IsPublic(r))))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.NeverSent, request.Locations[0], request.Name));
        }
    }

    private static void AnalyzeSend(OperationAnalysisContext context, State state, IInvocationOperation call, INamedTypeSymbol? enclosing)
    {
        if (ReadMessage(call, out var isExact) is not { } value)
        {
            state.SendsUnknown = true;
            return;
        }

        var type = (INamedTypeSymbol)value.Type!;
        if (!Discovery.KindsOf(type).Contains(call.TargetMethod.Name == "Stream" ? MessageKind.Stream : MessageKind.Request))
        {
            if (isExact)
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.NotARequest, value.Syntax.GetLocation(), type.Name));
            }

            state.SendsUnknown = true;
            return;
        }

        var senders = enclosing is null ? [] : HandledBy(enclosing, context.ContainingSymbol);
        if (senders.Length == 0)
        {
            state.Sends.Add((type, null, value.Syntax.GetLocation()));
            return;
        }

        // Something that happened may well lead to a command. A request inside a request is the problem.
        if (!senders.All(static s => Discovery.KindsOf(s).Contains(MessageKind.Notification)))
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.SendInHandler, NameLocation(call), type.Name));
        }

        foreach (var sender in senders)
        {
            state.Sends.Add((type, sender, value.Syntax.GetLocation()));
        }
    }

    private static void AnalyzePublish(OperationAnalysisContext context, State state, IInvocationOperation call, INamedTypeSymbol? enclosing)
    {
        if (ReadMessage(call, out var isExact) is not { } value)
        {
            return;
        }

        var type = (INamedTypeSymbol)value.Type!;
        if (Discovery.KindsOf(type).Contains(MessageKind.Notification))
        {
            if (type.AllInterfaces.Concat([type]).Any(static i => Discovery.Is(i, "IOutboxMessage")))
            {
                context.ReportDiagnostic(Diagnostic.Create(Diagnostics.OutboxIsSkipped, NameLocation(call), type.Name));
            }

            if (enclosing is null && type.IsGenericType)
            {
                state.Sends.Add((type, null, value.Syntax.GetLocation())); // to report that nobody listens
            }

            // Only to find circles.
            foreach (var publisher in enclosing is null ? [] : HandledBy(enclosing, context.ContainingSymbol))
            {
                state.Sends.Add((type, publisher, value.Syntax.GetLocation()));
            }
        }
        else if (isExact)
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.NotANotification, value.Syntax.GetLocation(), type.Name));
        }
    }

    /// <summary>The first argument as the caller wrote it, or null when its type says nothing about the message.</summary>
    /// <param name="call">The call.</param>
    /// <param name="isExact">False when the variable may hold a derived type.</param>
    private static IOperation? ReadMessage(IInvocationOperation call, out bool isExact)
    {
        // The compiler converts the argument to IRequest<T> or object. The interesting type is the one before that.
        var value = call.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 0)?.Value;
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }

        isExact = value is IObjectCreationOperation || value?.Type is { IsSealed: true } or { IsValueType: true };
        return value?.Type is { SpecialType: not SpecialType.System_Object } type && Discovery.IsConcrete(type) ? value : null;
    }

    /// <summary>Remembers the service of AddScoped&lt;T&gt;, AddScoped(typeof(T)) and AddDbContext&lt;T&gt;.</summary>
    private static void ReadScopedService(State state, IInvocationOperation call)
    {
        if (call.TargetMethod.ContainingNamespace?.ToDisplayString() != "Microsoft.Extensions.DependencyInjection")
        {
            return;
        }

        if (call.TargetMethod.TypeArguments.FirstOrDefault() is { } service)
        {
            state.ScopedServices.Add(service);
        }
        else if (call.Arguments.Select(static a => a.Value).OfType<ITypeOfOperation>().FirstOrDefault() is { } type)
        {
            state.ScopedServices.Add(type.TypeOperand.OriginalDefinition);
        }
    }

    /// <summary>Does the caller have a token that the called method would accept, but does not get?</summary>
    private static bool IsNotCancellable(Compilation compilation, ISymbol containing, IInvocationOperation call)
    {
        if (compilation.GetTypeByMetadataName("System.Threading.CancellationToken") is not { } token
            || containing is not IMethodSymbol caller || !caller.Parameters.Any(IsToken))
        {
            return false;
        }

        // A static local function or lambda cannot see the token of the method around it.
        for (var parent = call.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ILocalFunctionOperation { Symbol.IsStatic: true } or IAnonymousFunctionOperation { Symbol.IsStatic: true })
            {
                return false;
            }
        }

        var method = call.TargetMethod;
        if (method.Parameters.Any(IsToken))
        {
            return call.Arguments.Any(a => a.ArgumentKind == ArgumentKind.DefaultValue && a.Parameter is { } p && IsToken(p));
        }

        return method.ContainingType.GetMembers(method.Name).OfType<IMethodSymbol>().Any(other =>
            other.DeclaredAccessibility == Accessibility.Public && other.IsStatic == method.IsStatic && !other.IsGenericMethod && !method.IsGenericMethod
            && other.Parameters.Length == method.Parameters.Length + 1 && IsToken(other.Parameters[other.Parameters.Length - 1])
            && method.Parameters.Zip(other.Parameters, static (a, b) => SymbolEqualityComparer.Default.Equals(a.Type, b.Type)).All(static same => same));

        bool IsToken(IParameterSymbol p) => SymbolEqualityComparer.Default.Equals(p.Type, token);
    }

    /// <summary>Follows the sends from handler to handler and reports each circle once.</summary>
    private static void ReportCircles(CompilationAnalysisContext context, State state)
    {
        var edges = state.Sends.Where(static s => s.Sender is not null)
            .OrderBy(static s => s.Sender!.ToDisplayString(), System.StringComparer.Ordinal).ThenBy(static s => s.Request.ToDisplayString(), System.StringComparer.Ordinal)
            .ToLookup(static s => s.Sender!, SymbolEqualityComparer.Default);
        var done = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var start in edges.Select(static g => g.Key!))
        {
            Visit(start, []);
        }

        void Visit(ISymbol request, List<(ISymbol Request, Location Send)> path)
        {
            if (done.Contains(request))
            {
                return;
            }

            foreach (var send in edges[request])
            {
                path.Add((request, send.Location));
                var start = path.FindIndex(p => SymbolEqualityComparer.Default.Equals(p.Request, send.Request));
                if (start >= 0)
                {
                    var names = path.Skip(start).Select(static p => p.Request.Name).Concat([send.Request.Name]);
                    context.ReportDiagnostic(Diagnostic.Create(Diagnostics.SendCircle, path[start].Send, send.Request.Name, string.Join(" -> ", names)));
                }
                else
                {
                    Visit(send.Request, path);
                }

                path.RemoveAt(path.Count - 1);
            }

            done.Add(request);
        }
    }

    /// <summary>The requests that the code in a handler works for: that of the Handle method around it, or all of the class.</summary>
    private static ITypeSymbol[] HandledBy(INamedTypeSymbol handler, ISymbol containing)
    {
        var all = Discovery.HandledBy(handler).Select(static h => h.Message).ToArray();
        if (containing is IMethodSymbol { Parameters.Length: > 0 } method && all.FirstOrDefault(r => SymbolEqualityComparer.Default.Equals(r, method.Parameters[0].Type)) is { } own)
        {
            return [own];
        }

        return all;
    }

    private static INamedTypeSymbol? EnclosingType(ISymbol symbol, System.Func<INamedTypeSymbol, bool> matches)
    {
        for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (matches(type))
            {
                return type;
            }
        }

        return null;
    }

    private static bool Implements(INamedTypeSymbol? type, string contract)
        => type is not null && (Discovery.Is(type, contract) || type.AllInterfaces.Any(i => Discovery.Is(i, contract)));

    private static bool IsSingletonHandler(INamedTypeSymbol handler)
        => handler.GetAttributes().Any(static a => a.AttributeClass is { } c && Discovery.Is(c, Discovery.LifetimeAttribute) && a.ConstructorArguments.FirstOrDefault().Value is 1);

    private static bool IsDbContext(ITypeSymbol type)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t is { Name: "DbContext", ContainingNamespace.Name: "EntityFrameworkCore" })
            {
                return true;
            }
        }

        return false;
    }

    private static Location NameLocation(IInvocationOperation call)
        => call.Syntax is Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax syntax
            ? (syntax.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax member ? member.Name : syntax.Expression).GetLocation()
            : call.Syntax.GetLocation();
}
