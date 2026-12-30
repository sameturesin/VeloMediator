namespace VeloMediator.Generator;

// Plain values with equality. No symbol or syntax node may be stored here: it would defeat caching and keep compilations alive.

/// <param name="Response">The response of a request or the item of a stream query. Not used for a notification.</param>
/// <param name="Kind">The builder method that registers it: Request, Command, Query, Stream or Notification.</param>
/// <param name="CanFail">The response implements IFailureResult.</param>
/// <param name="Strategy">How the handlers of a notification run; otherwise null.</param>
/// <param name="Declaration">For a message that is declared partial in the same project; otherwise null.</param>
/// <param name="IsGeneric">The handler class has type arguments. A handler of its own replaces it for a request.</param>
internal sealed record HandlerModel(string Request, string Response, string Handler, string Kind, string Lifetime, bool CanFail, string? Strategy, MessageDeclaration? Declaration, bool IsGeneric);

/// <param name="Keyword">The words between partial and the name.</param>
internal sealed record MessageDeclaration(string Namespace, string Keyword, string Name);

/// <param name="Behaviors">The behaviors of [ModuleBehavior].</param>
/// <param name="Handlers">The handlers of [ModuleHandler].</param>
internal sealed record ModuleModel(string Namespace, string Name, EquatableArray<BehaviorModel> Behaviors, EquatableArray<HandlerModel> Handlers);

/// <param name="Message">The type of the message, or null when only the running program knows it.</param>
/// <param name="Response">The response, or null for a notification. Empty when the type of the request is not known.</param>
/// <param name="Attribute">The attribute that names the place of the call.</param>
internal sealed record InterceptedCall(string? Message, string? Response, string Attribute);

/// <param name="Target">The kind of message that the behavior is for.</param>
/// <param name="OpenType">The type as a typeof literal names it.</param>
/// <param name="Name">The type without type arguments.</param>
/// <param name="Parameters">The type parameters of the behavior with angle brackets, or an empty text.</param>
/// <param name="Request">The request, in terms of the type parameters.</param>
/// <param name="Response">The response, in terms of the type parameters.</param>
/// <param name="Constraints">The constraint clauses of the behavior, for the class that is generated around it.</param>
/// <param name="CallThroughInterface">The behavior implements Handle explicitly, so it cannot be called directly.</param>
/// <param name="Kind">See <see cref="Discovery.GenericMethodKind"/>; null means that <paramref name="Decisions"/> are used.</param>
internal sealed record BehaviorModel(
    MessageKind Target, string OpenType, string Name, string Parameters, string Request, string Response, string Constraints, bool CallThroughInterface, string? Kind, EquatableArray<BehaviorDecision> Decisions);

/// <param name="Test">The condition that recognizes the request.</param>
/// <param name="Arguments">The type arguments of the behavior with angle brackets, or null when it does not apply.</param>
internal sealed record BehaviorDecision(string Test, string? Arguments);
