namespace VeloMediator.Generator;

// Plain values with equality. No symbol or syntax node may be stored here: it would defeat caching and keep compilations alive.
internal sealed record HandlerModel(string Request, string Response, string Handler, string Kind, string Lifetime);

internal sealed record ModuleModel(string Namespace, string Name);

/// <param name="Kind">See <see cref="Discovery.GenericMethodKind"/>; null means that <paramref name="Decisions"/> are used.</param>
/// <param name="Constraints">The constraint clauses of the behavior, for the class that is generated around it.</param>
/// <param name="CallThroughInterface">The behavior implements Handle explicitly, so it cannot be called directly.</param>
internal sealed record BehaviorModel(string OpenType, string Name, string? Kind, string Constraints, bool CallThroughInterface, EquatableArray<BehaviorDecision> Decisions);

internal sealed record BehaviorDecision(string Request, string Response, bool Applies);
