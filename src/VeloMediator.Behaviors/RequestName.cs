using VeloMediator.Internal;

namespace VeloMediator.Behaviors;

/// <summary>The names of a request, made once.</summary>
internal static class RequestName<TRequest>
{
    public static readonly string Short = TypeNames.Short(typeof(TRequest));

    public static readonly string Full = TypeNames.Full(typeof(TRequest));
}
