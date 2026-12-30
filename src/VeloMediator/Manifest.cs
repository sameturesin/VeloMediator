using System.ComponentModel;

namespace VeloMediator;

/// <summary>
/// Closes a behavior over the internal requests of this module. Only needed when the application adds a behavior with constraints of
/// its own, for example <c>where TRequest : IAuditable</c>: the application cannot name the internal requests, so the module decides
/// for them. The application still chooses whether the behavior runs, and in which order.
/// </summary>
/// <param name="behaviorType">The behavior, for example <c>typeof(AuditBehavior&lt;,&gt;)</c>.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ModuleBehaviorAttribute(Type behaviorType) : Attribute
{
    /// <summary>The behavior.</summary>
    public Type BehaviorType { get; } = behaviorType;
}

/// <summary>
/// Registers a generic handler for one more type. Usually nobody needs this: a handler such as <c>Audit&lt;T&gt; where T : IEntity</c> is
/// registered for every <c>IEntity</c> that its own project can see. Use it for types that only this project knows, and for handlers with
/// several type parameters or without a constraint.
/// </summary>
/// <param name="handlerType">The handler with its type arguments, for example <c>typeof(Audit&lt;Invoice&gt;)</c>.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ModuleHandlerAttribute(Type handlerType) : Attribute
{
    /// <summary>The handler.</summary>
    public Type HandlerType { get; } = handlerType;
}

/// <summary>Written by the generator: the module of this assembly. Read by the generator of a referencing project, never at run time.</summary>
/// <param name="module">The module.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class MediatorManifestAttribute(Type module) : Attribute
{
    /// <summary>The module.</summary>
    public Type Module { get; } = module;
}

/// <summary>Written by the generator: a request that the module of this assembly handles. Read by the generator of a referencing project, never at run time.</summary>
/// <param name="request">The request.</param>
/// <param name="handler">Its handler.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class MediatorHandlerAttribute(Type request, Type handler) : Attribute
{
    /// <summary>The request.</summary>
    public Type Request { get; } = request;

    /// <summary>Its handler.</summary>
    public Type Handler { get; } = handler;
}

/// <summary>Written by the generator when the message map is on: a notification that a handler publishes. Never read at run time.</summary>
/// <param name="handler">The handler.</param>
/// <param name="notification">The notification.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class MediatorPublishesAttribute(Type handler, Type notification) : Attribute
{
    /// <summary>The handler.</summary>
    public Type Handler { get; } = handler;

    /// <summary>The notification.</summary>
    public Type Notification { get; } = notification;
}
