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

    public static IEnumerable<INamedTypeSymbol> HandlerInterfaces(INamedTypeSymbol type) => type.AllInterfaces.Where(static i => Is(i, "IRequestHandler`2"));

    /// <summary>The response types that a request declares. More than one is an error.</summary>
    public static IEnumerable<ITypeSymbol> Responses(ITypeSymbol request)
        => request.AllInterfaces.Where(static i => Is(i, "IRequest`1")).Select(static i => i.TypeArguments[0]);

    // AllInterfaces is transitive, so a project's own ICommand : ICommand<Result> is found as well.
    public static string KindOf(ITypeSymbol request)
        => request.AllInterfaces.Any(static i => Is(i, "ICommand`1")) ? "Command"
        : request.AllInterfaces.Any(static i => Is(i, "IQuery`1")) ? "Query"
        : "Request";

    /// <summary>A class that can be registered as a handler: not abstract, not generic, and visible to other files of its project.</summary>
    public static bool IsUsableHandler(INamedTypeSymbol type)
        => type is { TypeKind: TypeKind.Class, IsAbstract: false } && !IsGeneric(type) && IsVisibleInAssembly(type);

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

    /// <summary>Reads an AddBehavior call. The behavior is null when the argument is not an open generic typeof literal.</summary>
    /// <returns>False when the call is not MediatorBuilder.AddBehavior.</returns>
    public static bool TryReadAddBehavior(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken, out INamedTypeSymbol? behavior, out Location location)
    {
        var call = (InvocationExpressionSyntax)node;
        var argument = call.ArgumentList.Arguments.FirstOrDefault(static a => a.NameColon?.Name.Identifier.ValueText == "behaviorType") ?? call.ArgumentList.Arguments[0];
        behavior = null;
        location = argument.GetLocation();
        if (model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol { ContainingType: { Name: "MediatorBuilder" } builder } || !Is(builder, "MediatorBuilder"))
        {
            return false;
        }

        if (argument.Expression is TypeOfExpressionSyntax literal && model.GetTypeInfo(literal.Type, cancellationToken).Type is INamedTypeSymbol { IsUnboundGenericType: true } type)
        {
            behavior = type.OriginalDefinition;
        }

        return true;
    }

    /// <summary>Is this a class Behavior&lt;TRequest, TResponse&gt; that implements IPipelineBehavior&lt;TRequest, TResponse&gt;?</summary>
    public static bool HasSupportedShape(INamedTypeSymbol behavior)
        => behavior is { TypeKind: TypeKind.Class, IsAbstract: false, TypeParameters.Length: 2 }
            && behavior.ContainingType is not { IsGenericType: true }
            && behavior.AllInterfaces.Any(i => Is(i, "IPipelineBehavior`2")
                && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], behavior.TypeParameters[0])
                && SymbolEqualityComparer.Default.Equals(i.TypeArguments[1], behavior.TypeParameters[1]));

    /// <summary>
    /// Request, Command or Query when that constraint on a generic method implies all constraints of the behavior; otherwise null,
    /// and the constraints must be evaluated for each request.
    /// </summary>
    public static string? GenericMethodKind(INamedTypeSymbol behavior)
    {
        var (request, response) = (behavior.TypeParameters[0], behavior.TypeParameters[1]);
        if (HasFlagConstraint(request) || HasFlagConstraint(response) || response.ConstraintTypes.Length > 0)
        {
            return null;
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

    /// <summary>Would the compiler accept behavior&lt;request, response&gt;?</summary>
    public static bool SatisfiesConstraints(Compilation compilation, INamedTypeSymbol behavior, ITypeSymbol request, ITypeSymbol response)
    {
        ITypeSymbol[] arguments = [request, response];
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
}
