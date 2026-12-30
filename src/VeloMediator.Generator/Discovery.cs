using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VeloMediator.Generator;

/// <summary>The rules that the generator and the analyzer share. Both must agree on what is a handler, a module or a behavior.</summary>
internal static class Discovery
{
    public const string ModuleAttribute = "VeloMediator.MediatorModuleAttribute";
    public const string LifetimeAttribute = "HandlerLifetimeAttribute";

    /// <summary>Is this a constructed or original form of the VeloMediator type with this metadata name?</summary>
    public static bool Is(ITypeSymbol type, string metadataName)
        => type.OriginalDefinition.MetadataName == metadataName && type.ContainingNamespace is { Name: "VeloMediator", ContainingNamespace.IsGlobalNamespace: true };

    /// <summary>The messages that a class handles, one for each handler interface.</summary>
    public static IEnumerable<HandledMessage> HandledBy(INamedTypeSymbol type)
        => type.AllInterfaces.Select(i => (Interface: i, Kind: KindOfInterface(i, "Handler"))).Where(static x => x.Kind is not null)
            .Select(x => new HandledMessage(x.Kind!.Value, x.Interface.TypeArguments[0], x.Interface.TypeArguments[x.Interface.TypeArguments.Length - 1], type));

    /// <summary>The kind of message that a handler or behavior interface is for.</summary>
    private static MessageKind? KindOfInterface(INamedTypeSymbol type, string role)
        => Is(type, role == "Handler" ? "IRequestHandler`2" : "IPipelineBehavior`2") ? MessageKind.Request
        : Is(type, role == "Handler" ? "IStreamQueryHandler`2" : "IStreamBehavior`2") ? MessageKind.Stream
        : Is(type, role == "Handler" ? "INotificationHandler`1" : "INotificationBehavior`1") ? MessageKind.Notification
        : null;

    /// <summary>The kinds of message that a type is. More than one is an error.</summary>
    public static IEnumerable<MessageKind> KindsOf(ITypeSymbol type)
    {
        if (Responses(type).Any())
        {
            yield return MessageKind.Request;
        }

        if (type.AllInterfaces.Any(static i => Is(i, "IStreamQuery`1")))
        {
            yield return MessageKind.Stream;
        }

        if (type.AllInterfaces.Any(static i => Is(i, "INotification")))
        {
            yield return MessageKind.Notification;
        }
    }

    /// <summary>A message type that can have instances: not abstract, not an interface, not an open generic.</summary>
    public static bool IsConcrete(ITypeSymbol type) => type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false };

    /// <summary>The response types that a request declares. More than one is an error.</summary>
    public static IEnumerable<ITypeSymbol> Responses(ITypeSymbol request)
        => request.AllInterfaces.Where(static i => Is(i, "IRequest`1")).Select(static i => i.TypeArguments[0]);

    // AllInterfaces is transitive, so a project's own ICommand : ICommand<Result> is found as well.
    public static string RegistrationOf(HandledMessage message) => message.Kind != MessageKind.Request ? message.Kind.ToString() : RegistrationOf(message.Message);

    private static string RegistrationOf(ITypeSymbol request)
        => request.AllInterfaces.Any(static i => Is(i, "ICommand`1")) ? "Command"
        : request.AllInterfaces.Any(static i => Is(i, "IQuery`1")) ? "Query"
        : "Request";

    public static string StrategyOf(ITypeSymbol notification)
        => notification.GetAttributes().FirstOrDefault(static a => a.AttributeClass is { } c && Is(c, "NotificationStrategyAttribute")) is { ConstructorArguments.Length: 1 } attribute
            ? attribute.ConstructorArguments[0].Value switch { 1 => "SequentialContinueOnError", 2 => "Parallel", 3 => "Background", _ => "Sequential" }
            : "Sequential";

    public static bool IsQuery(ITypeSymbol message) => message.AllInterfaces.Any(static i => Is(i, "IQuery`1") || Is(i, "IStreamQuery`1"));

    /// <summary>A class that can be registered as a handler: not abstract, not generic, and visible to other files of its project.</summary>
    public static bool IsUsableHandler(INamedTypeSymbol type)
        => type is { TypeKind: TypeKind.Class, IsAbstract: false } && !IsGeneric(type) && IsVisibleInAssembly(type);

    /// <summary>A handler class with type parameters of its own. It is registered once for each type that <see cref="Close"/> finds.</summary>
    public static bool IsGenericHandler(INamedTypeSymbol type)
        => type is { TypeKind: TypeKind.Class, IsAbstract: false, Arity: > 0 } && (type.ContainingType is null || !IsGeneric(type.ContainingType))
            && IsVisibleInAssembly(type) && HandledBy(type).Any();

    /// <summary>
    /// The handler for every type that it can be meant for: with one type parameter that follows from each message, and with a constraint
    /// that the application has made itself. A constraint such as <c>IEquatable</c> would mean half of the framework.
    /// </summary>
    public static IEnumerable<INamedTypeSymbol> Close(Compilation compilation, INamedTypeSymbol handler, CancellationToken cancellationToken)
    {
        if (handler.Arity != 1 || !HandledBy(handler).All(h => Mentions(h.Message, handler.TypeParameters[0])))
        {
            yield break;
        }

        var constraints = handler.TypeParameters[0].ConstraintTypes.OfType<INamedTypeSymbol>().Where(static c => !IsFramework(c)).ToArray();
        if (constraints.Length == 0)
        {
            yield break;
        }

        var homes = new HashSet<string>(constraints.Select(static c => c.ContainingAssembly.Name));
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols.Concat([compilation.Assembly]))
        {
            // A type can only fulfill the constraint when its assembly knows it. This leaves out the framework without reading it.
            if (!homes.Contains(assembly.Name) && !SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly)
                && !assembly.Modules.Any(m => m.ReferencedAssemblies.Any(r => homes.Contains(r.Name))))
            {
                continue;
            }

            foreach (var type in AllTypes(assembly.GlobalNamespace, cancellationToken))
            {
                if (IsConcrete(type) && !type.IsStatic && !type.IsRefLikeType && !IsGeneric(type) && IsAccessible(compilation, type) && SatisfiesConstraints(compilation, handler, [type]))
                {
                    yield return handler.Construct(type);
                }
            }
        }

        static bool IsFramework(ITypeSymbol type)
        {
            var space = type.ContainingNamespace;
            while (space is { IsGlobalNamespace: false, ContainingNamespace.IsGlobalNamespace: false })
            {
                space = space.ContainingNamespace;
            }

            return space is null or { Name: "System" or "Microsoft" };
        }
    }

    /// <summary>The handlers that a module declares with [ModuleHandler]. Null for one that cannot be registered.</summary>
    public static IEnumerable<(INamedTypeSymbol? Handler, AttributeData Attribute)> ModuleHandlers(Compilation compilation, INamedTypeSymbol module)
        => module.GetAttributes()
            .Where(static a => a.AttributeClass is { } c && Is(c, "ModuleHandlerAttribute") && a.ConstructorArguments.Length == 1)
            .Select(a => (a.ConstructorArguments[0].Value is INamedTypeSymbol { IsUnboundGenericType: false, IsAbstract: false, Arity: > 0 } type && IsAccessibleWithArguments(compilation, type)
                && HandledBy(type).Any() && HandledBy(type).All(IsRegistered) ? type : null, a));

    private static bool IsAccessibleWithArguments(Compilation compilation, ITypeSymbol type)
        => type is IArrayTypeSymbol array ? IsAccessibleWithArguments(compilation, array.ElementType)
        : type is INamedTypeSymbol named && IsAccessible(compilation, named) && named.TypeArguments.All(a => IsAccessibleWithArguments(compilation, a));

    /// <summary>All handlers that the modules of this project declare with [ModuleHandler].</summary>
    public static IEnumerable<INamedTypeSymbol> OwnModuleHandlers(Compilation compilation, CancellationToken cancellationToken)
        => compilation.GetTypeByMetadataName(ModuleAttribute) is not { } marker ? []
            : AllTypes(compilation.Assembly.GlobalNamespace, cancellationToken)
                .Where(t => t.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker)))
                .SelectMany(m => ModuleHandlers(compilation, m)).Select(static h => h.Handler).OfType<INamedTypeSymbol>();

    /// <summary>
    /// Each handler once, and no generic handler for a request that has one of its own: that is the exception from the general case. A
    /// notification reaches both.
    /// </summary>
    public static IEnumerable<HandledMessage> WithoutReplaced(IReadOnlyCollection<HandledMessage> all)
    {
        var own = new HashSet<ISymbol>(all.Where(static h => h.Kind != MessageKind.Notification && !h.Handler.IsGenericType).Select(static h => h.Message), SymbolEqualityComparer.Default);
        return all.Where(h => h.Kind == MessageKind.Notification || !h.Handler.IsGenericType || !own.Contains(h.Message))
            .GroupBy(static h => (h.Handler, h.Message), PairComparer.Instance).Select(static g => g.First());
    }

    private sealed class PairComparer : IEqualityComparer<(INamedTypeSymbol, ITypeSymbol)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((INamedTypeSymbol, ITypeSymbol) x, (INamedTypeSymbol, ITypeSymbol) y)
            => SymbolEqualityComparer.Default.Equals(x.Item1, y.Item1) && SymbolEqualityComparer.Default.Equals(x.Item2, y.Item2);

        public int GetHashCode((INamedTypeSymbol, ITypeSymbol) x)
            => unchecked((SymbolEqualityComparer.Default.GetHashCode(x.Item1) * 31) + SymbolEqualityComparer.Default.GetHashCode(x.Item2));
    }

    public static bool IsGeneric(INamedTypeSymbol type)
    {
        for (var t = type; t is not null; t = t.ContainingType)
        {
            if (t.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Can another file of the same assembly name this type?</summary>
    public static bool IsVisibleInAssembly(ITypeSymbol type)
    {
        for (var t = type as INamedTypeSymbol; t is not null; t = t.ContainingType)
        {
            if (t.IsFileLocal || t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidModule(INamedTypeSymbol type)
        => type is { TypeKind: TypeKind.Class, IsGenericType: false, IsStatic: false, IsFileLocal: false, ContainingType: null }
            && type.DeclaringSyntaxReferences.All(static r => r.GetSyntax() is not TypeDeclarationSyntax d || d.Modifiers.Any(SyntaxKind.PartialKeyword));

    public static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceOrTypeSymbol root, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var member in root.GetMembers())
        {
            if (member is INamedTypeSymbol type)
            {
                yield return type;
            }

            if (member is INamespaceOrTypeSymbol container)
            {
                foreach (var nested in AllTypes(container, cancellationToken))
                {
                    yield return nested;
                }
            }
        }
    }

    public static bool LooksLikeAddBehavior(SyntaxNode node)
        => node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddBehavior" }, ArgumentList.Arguments.Count: > 0 };

    public static bool LooksLikeAddMediator(SyntaxNode node)
        => node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddMediator" } };

    public static bool IsAddMediator(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
        => Called(node, model, cancellationToken) is { ContainingType: { } type } && Is(type, "MediatorServiceCollectionExtensions");

    /// <summary>
    /// The method that a call means. While the generator runs, a module of the same project does not implement its interface yet, so
    /// a call around AddModule may still contain an error and only have a candidate.
    /// </summary>
    private static IMethodSymbol? Called(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
        => model.GetSymbolInfo(node, cancellationToken) is var info ? (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) as IMethodSymbol : null;

    /// <summary>
    /// The names of all modules in AddModule&lt;T&gt; calls of a project. Only syntax is read, because an editor asks for this on every
    /// change. Two modules with the same class name in different namespaces are therefore not told apart.
    /// </summary>
    public static HashSet<string> AddedModules(Compilation compilation)
        => [.. compilation.SyntaxTrees
            .SelectMany(static t => t.GetRoot().DescendantNodes())
            .OfType<GenericNameSyntax>()
            .Where(static n => n.Identifier.ValueText == "AddModule" && n.TypeArgumentList.Arguments.Count == 1)
            .Select(static n => n.TypeArgumentList.Arguments[0] switch
            {
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                SimpleNameSyntax name => name.Identifier.ValueText,
                _ => "",
            })];

    /// <summary>Reads an AddBehavior call. The behavior is null when the argument is not a typeof literal of a class or an open generic class.</summary>
    /// <returns>False when the call is not MediatorBuilder.AddBehavior.</returns>
    public static bool TryReadAddBehavior(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken, out INamedTypeSymbol? behavior, out Location location)
    {
        var call = (InvocationExpressionSyntax)node;
        var argument = call.ArgumentList.Arguments.FirstOrDefault(static a => a.NameColon?.Name.Identifier.ValueText == "behaviorType") ?? call.ArgumentList.Arguments[0];
        behavior = null;
        location = argument.GetLocation();
        if (Called(call, model, cancellationToken) is not { ContainingType: { Name: "MediatorBuilder" } builder } || !Is(builder, "MediatorBuilder"))
        {
            return false;
        }

        if (argument.Expression is TypeOfExpressionSyntax literal && model.GetTypeInfo(literal.Type, cancellationToken).Type is INamedTypeSymbol type)
        {
            behavior = OpenBehavior(type);
        }

        return true;
    }

    /// <summary>The definition of a type that a typeof literal names, or null when it is a constructed generic type.</summary>
    private static INamedTypeSymbol? OpenBehavior(INamedTypeSymbol type) => type.IsUnboundGenericType || !type.IsGenericType ? type.OriginalDefinition : null;

    /// <summary>The behaviors that a module declares with [ModuleBehavior].</summary>
    public static IEnumerable<(INamedTypeSymbol? Behavior, AttributeData Attribute)> ModuleBehaviors(INamedTypeSymbol module)
        => module.GetAttributes()
            .Where(static a => a.AttributeClass is { } c && Is(c, "ModuleBehaviorAttribute") && a.ConstructorArguments.Length == 1)
            .Select(static a => (a.ConstructorArguments[0].Value is INamedTypeSymbol type ? OpenBehavior(type) : null, a));

    /// <summary>The single behavior interface that a class implements, or null.</summary>
    public static INamedTypeSymbol? BehaviorInterface(INamedTypeSymbol behavior)
    {
        var all = behavior.AllInterfaces.Where(static i => KindOfInterface(i, "Behavior") is not null).Take(2).ToArray();
        return all.Length == 1 ? all[0] : null;
    }

    /// <summary>The kind of message that a behavior of a supported shape is for.</summary>
    public static MessageKind TargetOf(INamedTypeSymbol behavior) => KindOfInterface(BehaviorInterface(behavior)!, "Behavior")!.Value;

    public static bool IsBehavior(INamedTypeSymbol type) => type.AllInterfaces.Any(static i => KindOfInterface(i, "Behavior") is not null);

    /// <summary>
    /// Is this a class that implements one behavior interface once, and whose type parameters all follow from the message and the response?
    /// </summary>
    public static bool HasSupportedShape(INamedTypeSymbol behavior)
        => behavior is { TypeKind: TypeKind.Class, IsAbstract: false }
            && (behavior.ContainingType is null || !IsGeneric(behavior.ContainingType))
            && BehaviorInterface(behavior) is { } i
            && behavior.TypeParameters.All(p => Mentions(i, p));

    private static bool Mentions(ITypeSymbol type, ITypeParameterSymbol parameter) => type switch
    {
        ITypeParameterSymbol p => SymbolEqualityComparer.Default.Equals(p, parameter),
        INamedTypeSymbol n => n.TypeArguments.Any(a => Mentions(a, parameter)),
        IArrayTypeSymbol a => Mentions(a.ElementType, parameter),
        _ => false,
    };

    /// <summary>
    /// Request, Command, Query, Stream or Notification when that constraint on a generic method implies all constraints of the
    /// behavior; otherwise null, and the behavior must be matched with each message.
    /// </summary>
    public static string? GenericMethodKind(INamedTypeSymbol behavior)
    {
        if (BehaviorInterface(behavior) is { TypeArguments.Length: 1 } single)
        {
            return behavior.TypeParameters.Length == 1 && SymbolEqualityComparer.Default.Equals(single.TypeArguments[0], behavior.TypeParameters[0])
                && !HasFlagConstraint(behavior.TypeParameters[0]) && behavior.TypeParameters[0].ConstraintTypes.All(static c => Is(c, "INotification"))
                ? "Notification"
                : null;
        }

        if (behavior.TypeParameters.Length != 2 || BehaviorInterface(behavior) is not { } i
            || !SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], behavior.TypeParameters[0])
            || !SymbolEqualityComparer.Default.Equals(i.TypeArguments[1], behavior.TypeParameters[1]))
        {
            return null;
        }

        var (request, response) = (behavior.TypeParameters[0], behavior.TypeParameters[1]);
        if (HasFlagConstraint(request) || HasFlagConstraint(response) || response.ConstraintTypes.Length > 0)
        {
            return null;
        }

        if (TargetOf(behavior) == MessageKind.Stream)
        {
            return request.ConstraintTypes.All(c => c is INamedTypeSymbol n && Is(c, "IStreamQuery`1") && SymbolEqualityComparer.Default.Equals(n.TypeArguments[0], response)) ? "Stream" : null;
        }

        var kind = "Request";
        foreach (var constraint in request.ConstraintTypes)
        {
            if (constraint is not INamedTypeSymbol { TypeArguments.Length: 1 } named || !SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], response))
            {
                return null;
            }

            if (Is(constraint, "IRequest`1"))
            {
                continue;
            }

            var constraintKind = Is(constraint, "ICommand`1") ? "Command" : Is(constraint, "IQuery`1") ? "Query" : null;
            if (constraintKind is null || (kind != "Request" && kind != constraintKind))
            {
                return null;
            }

            kind = constraintKind;
        }

        return kind;

        static bool HasFlagConstraint(ITypeParameterSymbol p)
            => p.HasConstructorConstraint || p.HasReferenceTypeConstraint || p.HasValueTypeConstraint || p.HasUnmanagedTypeConstraint;
    }

    /// <summary>The type arguments with which the behavior handles this message, or null when it does not apply to it.</summary>
    public static ITypeSymbol[]? Match(Compilation compilation, INamedTypeSymbol behavior, HandledMessage handled)
    {
        if (TargetOf(behavior) != handled.Kind)
        {
            return null;
        }

        var pattern = BehaviorInterface(behavior)!;
        var arguments = new ITypeSymbol?[behavior.TypeParameters.Length];
        if (!Unify(pattern.TypeArguments[0], handled.Message) || !Unify(pattern.TypeArguments[pattern.TypeArguments.Length - 1], handled.Response))
        {
            return null;
        }

        var found = arguments.OfType<ITypeSymbol>().ToArray();
        return found.Length == arguments.Length && SatisfiesConstraints(compilation, behavior, found) ? found : null;

        bool Unify(ITypeSymbol expected, ITypeSymbol actual)
        {
            switch (expected)
            {
                case ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } p:
                    arguments[p.Ordinal] ??= actual;
                    return SymbolEqualityComparer.Default.Equals(arguments[p.Ordinal], actual);
                case INamedTypeSymbol { IsGenericType: true } e:
                    return actual is INamedTypeSymbol a && SymbolEqualityComparer.Default.Equals(e.OriginalDefinition, a.OriginalDefinition)
                        && e.TypeArguments.Zip(a.TypeArguments, Unify).All(static same => same);
                case IArrayTypeSymbol e:
                    return actual is IArrayTypeSymbol other && e.Rank == other.Rank && Unify(e.ElementType, other.ElementType);
                default:
                    return SymbolEqualityComparer.Default.Equals(expected, actual);
            }
        }
    }

    private static bool SatisfiesConstraints(Compilation compilation, INamedTypeSymbol behavior, ITypeSymbol[] arguments)
    {
        for (var i = 0; i < arguments.Length; i++)
        {
            var (parameter, argument) = (behavior.TypeParameters[i], arguments[i]);
            if ((parameter.HasReferenceTypeConstraint && !argument.IsReferenceType)
                || (parameter.HasValueTypeConstraint && (!argument.IsValueType || argument.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T))
                || (parameter.HasUnmanagedTypeConstraint && !argument.IsUnmanagedType)
                || (parameter.HasConstructorConstraint && !HasPublicConstructor(argument)))
            {
                return false;
            }

            foreach (var constraint in parameter.ConstraintTypes)
            {
                var conversion = compilation.ClassifyConversion(argument, Substitute(constraint));
                if (!conversion.IsIdentity && !(conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing)))
                {
                    return false;
                }
            }
        }

        return true;

        static bool HasPublicConstructor(ITypeSymbol type)
            => type.IsValueType || (type is INamedTypeSymbol { IsAbstract: false } named
                && named.InstanceConstructors.Any(static c => c.Parameters.IsEmpty && c.DeclaredAccessibility == Accessibility.Public));

        ITypeSymbol Substitute(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } p => arguments[p.Ordinal],
            INamedTypeSymbol { IsGenericType: true } n => n.OriginalDefinition.Construct([.. n.TypeArguments.Select(Substitute)]),
            IArrayTypeSymbol a => compilation.CreateArrayTypeSymbol(Substitute(a.ElementType), a.Rank),
            _ => type,
        };
    }

    /// <summary>Can generated code of this compilation name the type?</summary>
    public static bool IsAccessible(Compilation compilation, ITypeSymbol type)
        => IsVisibleInAssembly(type) && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);

    /// <summary>The messages that this project handles.</summary>
    public static IEnumerable<HandledMessage> OwnMessages(Compilation compilation, CancellationToken cancellationToken)
    {
        var own = AllTypes(compilation.Assembly.GlobalNamespace, cancellationToken).Where(static t => IsUsableHandler(t) || IsGenericHandler(t)).ToArray();
        return WithoutReplaced(
        [
            .. own.SelectMany(t => t.IsGenericType ? Close(compilation, t, cancellationToken) : [t]).Concat(OwnModuleHandlers(compilation, cancellationToken))
                .SelectMany(HandledBy).Where(IsRegistered),
        ]);
    }

    /// <summary>Does the generator register this handler? Not when other files cannot name the types, or when no such notification can exist.</summary>
    public static bool IsRegistered(HandledMessage handled)
        => IsVisibleInAssembly(handled.Message) && IsVisibleInAssembly(handled.Response) && (handled.Kind != MessageKind.Notification || IsConcrete(handled.Message));

    /// <summary>The modules of referenced projects, read from the attributes that their generator wrote.</summary>
    public static IEnumerable<ReferencedModule> ReferencedModules(Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The cheap test first: reading the attributes of every framework assembly would be slow.
            if (!assembly.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => r.Name == "VeloMediator")))
            {
                continue;
            }

            INamedTypeSymbol? module = null;
            var messages = new List<HandledMessage>();
            foreach (var attribute in assembly.GetAttributes())
            {
                if (attribute.AttributeClass is not { } type)
                {
                    continue;
                }

                if (Is(type, "MediatorManifestAttribute") && attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol m)
                {
                    module = m;
                }
                else if (Is(type, "MediatorHandlerAttribute") && attribute.ConstructorArguments.Length == 2
                    && attribute.ConstructorArguments[0].Value is ITypeSymbol message && attribute.ConstructorArguments[1].Value is INamedTypeSymbol handler)
                {
                    messages.AddRange(HandledBy(handler).Where(h => SymbolEqualityComparer.Default.Equals(h.Message, message)));
                }
            }

            if (module is not null)
            {
                yield return new(module, messages);
            }
        }
    }
}

internal enum MessageKind
{
    Request,
    Stream,
    Notification,
}

/// <summary>A message and a class that handles it. Holds symbols, so it must not be stored in the incremental pipeline.</summary>
internal readonly struct HandledMessage(MessageKind kind, ITypeSymbol message, ITypeSymbol response, INamedTypeSymbol handler)
{
    public MessageKind Kind { get; } = kind;
    public ITypeSymbol Message { get; } = message;

    /// <summary>The response of a request, the item of a stream query, and for a notification the message again.</summary>
    public ITypeSymbol Response { get; } = response;
    public INamedTypeSymbol Handler { get; } = handler;
}

/// <summary>The module of a referenced project.</summary>
internal sealed class ReferencedModule(INamedTypeSymbol module, List<HandledMessage> messages)
{
    public INamedTypeSymbol Module { get; } = module;
    public List<HandledMessage> Messages { get; } = messages;

    /// <summary>Did the module decide for its internal messages, with [ModuleBehavior]?</summary>
    public bool Declares(INamedTypeSymbol behavior) => Discovery.ModuleBehaviors(Module).Any(b => SymbolEqualityComparer.Default.Equals(b.Behavior, behavior));
}
