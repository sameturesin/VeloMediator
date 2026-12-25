namespace VeloMediator.Generator;

// Plain values with equality. No symbol or syntax node may be stored here: it would defeat caching and keep compilations alive.

/// <param name="CanFail">The response implements IFailureResult.</param>
internal sealed record HandlerModel(string Request, string Response, string Handler, string Kind, string Lifetime, bool CanFail);

/// <param name="Behaviors">The behaviors of [ModuleBehavior].</param>
internal sealed record ModuleModel(string Namespace, string Name, EquatableArray<BehaviorModel> Behaviors);

/// <param name="OpenType">The type as a typeof literal names it.</param>
/// <param name="Name">The type without type arguments.</param>
/// <param name="Parameters">The type parameters of the behavior with angle brackets, or an empty text.</param>
/// <param name="Request">The request, in terms of the type parameters.</param>
/// <param name="Response">The response, in terms of the type parameters.</param>
/// <param name="Constraints">The constraint clauses of the behavior, for the class that is generated around it.</param>
/// <param name="CallThroughInterface">The behavior implements Handle explicitly, so it cannot be called directly.</param>
/// <param name="Kind">See <see cref="Discovery.GenericMethodKind"/>; null means that <paramref name="Decisions"/> are used.</param>
internal sealed record BehaviorModel(
    string OpenType, string Name, string Parameters, string Request, string Response, string Constraints, bool CallThroughInterface, string? Kind, EquatableArray<BehaviorDecision> Decisions);

/// <param name="Test">The condition that recognizes the request.</param>
/// <param name="Arguments">The type arguments of the behavior with angle brackets, or null when it does not apply.</param>
internal sealed record BehaviorDecision(string Test, string? Arguments);
