namespace VeloMediator;

/// <summary>
/// Lets a behavior see whether a response is a failure. Implement it on your result type next to <see cref="IFailureResult{TSelf}"/>,
/// so that a failed response is not cached, and is logged and audited as a failure.
/// </summary>
public interface IHasFailure
{
    /// <summary>Why the request failed, or null when it succeeded.</summary>
    Failure? Failure { get; }
}

/// <summary>
/// The caller needs a permission. With several attributes, all of them are needed. The attribute does nothing on its own: a behavior
/// such as <c>AuthorizationBehavior</c> checks it, and the build fails when the application has added none.
/// </summary>
/// <param name="permission">The name of the permission. Its meaning belongs to the application.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission) : Attribute
{
    /// <summary>The name of the permission.</summary>
    public string Permission { get; } = permission;
}

/// <summary>
/// Says that a request is meant to be open to every caller. It only answers the question of the diagnostics VMED030 (a command) and VMED042
/// (a tool for an AI model).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class AllowEveryoneAttribute : Attribute;

/// <summary>
/// The request works only while a feature is switched on. With several attributes, all of them must be on. The attribute does nothing on
/// its own: a behavior such as <c>FeatureBehavior</c> checks it, and the build warns when the application has added none.
/// </summary>
/// <param name="feature">The name of the feature. Its meaning belongs to the application.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class RequireFeatureAttribute(string feature) : Attribute
{
    /// <summary>The name of the feature.</summary>
    public string Feature { get; } = feature;
}

/// <summary>
/// An AI model may call this query as a tool. The attribute does nothing on its own: the package <c>VeloMediator.AI</c> makes the tools.
/// The query also needs a <see cref="RequirePermissionAttribute"/> or an <see cref="AllowEveryoneAttribute"/>, and the build fails without
/// one. A command cannot be a tool.
/// </summary>
/// <param name="description">What the query answers and when to use it, written for the model.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class AIToolAttribute(string description) : Attribute
{
    /// <summary>What the query answers and when to use it, written for the model.</summary>
    public string Description { get; } = description;

    /// <summary>The name of the tool, at most 64 letters, digits, <c>_</c> and <c>-</c>. Null means the name of the class.</summary>
    public string? Name { get; set; }
}

/// <summary>Who may get a cached response.</summary>
public enum CacheScope
{
    /// <summary>The response is the same for every caller.</summary>
    Everyone = 0,

    /// <summary>The response depends on the user.</summary>
    User = 1,

    /// <summary>The response depends on the group of the user, for example a department or a tenant.</summary>
    Group = 2,
}

/// <summary>
/// The response of this query may be cached. Only successful responses are stored. The query must also implement <see cref="ICacheKey"/>.
/// </summary>
/// <param name="scope">Who may get the stored response. There is no default, because a wrong one shows data to the wrong person.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class CachedAttribute(CacheScope scope) : Attribute
{
    /// <summary>Who may get the stored response.</summary>
    public CacheScope Scope { get; } = scope;

    /// <summary>How long the response is valid. 0 means the default of the cache.</summary>
    public int ExpirationSeconds { get; set; }

    /// <summary>
    /// How long one server may keep the response in its own memory. 0 means as long as <see cref="ExpirationSeconds"/>. When several
    /// servers share no distributed cache, this is how long another server may still answer with a response that a command has made
    /// invalid. With a shared one, the others notice it within a few seconds.
    /// </summary>
    public int LocalExpirationSeconds { get; set; }

    /// <summary>Names under which a command can make the response invalid.</summary>
#pragma warning disable CA1819 // Attributes can only take arrays.
    public string[] Tags { get; set; } = [];
#pragma warning restore CA1819
}

/// <summary>Tells apart the cached responses of one query type.</summary>
public interface ICacheKey
{
    /// <summary>A text that contains everything the response depends on. The type, the user and the group are added by the behavior.</summary>
    string CacheKey { get; }
}

/// <summary>
/// Tags that depend on the content of a message, such as <c>order:7</c>. On a cached query they are added to those of
/// <see cref="CachedAttribute"/>; on a command they are made invalid when it succeeds.
/// </summary>
public interface ICacheTags
{
    /// <summary>The tags.</summary>
    IEnumerable<string> CacheTags { get; }
}

/// <summary>When this command succeeds, cached responses with one of the tags are not used any more.</summary>
/// <param name="tags">The tags.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
#pragma warning disable CA1819 // Attributes can only take arrays.
public sealed class InvalidatesCacheAttribute(params string[] tags) : Attribute
{
    /// <summary>The tags.</summary>
    public string[] Tags { get; } = tags;
}
#pragma warning restore CA1819

/// <summary>Changes the time limit and the retries of one request. What is not set comes from the options of the behavior.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class ResilienceAttribute : Attribute
{
    /// <summary>
    /// The time limit for the request with all its retries. 0 means the default. For a stream query, the limit for each wait for an item.
    /// </summary>
    public double TimeoutSeconds { get; set; }

    /// <summary>
    /// How often a failed attempt is repeated. -1 means the default, which is 0 for commands: only you know whether running a command
    /// twice does harm. A stream query cannot be repeated, because the caller has already received items.
    /// </summary>
    public int Retries { get; set; } = -1;

    /// <summary>The name of a resilience pipeline of the application. It replaces the time limit and the retries.</summary>
    public string? Pipeline { get; set; }
}

/// <summary>
/// The handler of this request depends on something that can break, such as the service of a payment provider. While it is broken, the
/// request fails at once instead of waiting for it again. Requests with the same name share one circuit. The attribute does nothing on its
/// own: a behavior such as <c>CircuitBreakerBehavior</c> carries it out, and the build warns when the application has added none.
/// </summary>
/// <param name="circuit">The name of what the handler depends on, for example <c>payments</c>.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class CircuitBreakerAttribute(string circuit) : Attribute
{
    /// <summary>The name of what the handler depends on.</summary>
    public string Circuit { get; } = circuit;
}

/// <summary>
/// Written on a behavior: it gives a message attribute its effect. The build reports attributes for which the application has added no
/// such behavior. Use it on your own behavior when it takes the place of a ready-made one.
/// </summary>
/// <param name="attributeType">The message attribute, for example <c>typeof(RequirePermissionAttribute)</c>.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class HonorsAttribute(Type attributeType) : Attribute
{
    /// <summary>The message attribute.</summary>
    public Type AttributeType { get; } = attributeType;
}
