namespace VeloMediator;

/// <summary>How long a handler instance lives.</summary>
public enum Lifetime
{
    /// <summary>One instance for each scope. The default.</summary>
    Scoped,

    /// <summary>One instance for each service provider. Only for handlers whose dependencies are all singletons.</summary>
    Singleton,

    /// <summary>A new instance for each call.</summary>
    Transient,
}

/// <summary>Changes the lifetime of a handler. Without it a handler is scoped.</summary>
/// <param name="lifetime">The lifetime.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class HandlerLifetimeAttribute(Lifetime lifetime) : Attribute
{
    /// <summary>The lifetime of the handler.</summary>
    public Lifetime Lifetime => lifetime;
}
