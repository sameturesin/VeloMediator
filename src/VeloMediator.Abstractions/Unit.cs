namespace VeloMediator;

/// <summary>The response of a request that has nothing to return. All values are equal.</summary>
public readonly record struct Unit
{
    /// <summary>The only value.</summary>
    public static Unit Value => default;

    /// <inheritdoc />
    public override string ToString() => "()";
}
