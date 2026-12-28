using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>
/// The last pipeline step. The generator derives one class for each handler, so that the call to the handler is not
/// shared generic code and the JIT can call it directly (ADR 0004). Infrastructure for generated code.
/// </summary>
/// <typeparam name="TRequest">The request.</typeparam>
/// <typeparam name="TResponse">The response.</typeparam>
/// <typeparam name="THandler">The handler.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class HandlerNode<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>
    : PipelineNode<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where THandler : class, IRequestHandler<TRequest, TResponse>
{
    // Nodes belong to one provider. Only a singleton handler is kept, and only after it was constructed successfully.
    private THandler? _singleton;

    internal bool IsSingleton;

    /// <summary>Gets the handler for the current scope.</summary>
    /// <param name="services">The provider of the current scope.</param>
    /// <returns>The handler.</returns>
    [DebuggerStepThrough, StackTraceHidden]
    protected THandler Resolve(IServiceProvider services) => _singleton ?? Get(services);

    /// <summary>Creates a failed response of a type that can represent one.</summary>
    /// <typeparam name="T">The response.</typeparam>
    /// <param name="failure">Why the request failed.</param>
    /// <returns>The response.</returns>
    protected static T CreateFailure<T>(Failure failure)
        where T : IFailureResult<T> => T.FromFailure(failure);

    [DebuggerStepThrough, StackTraceHidden, MethodImpl(MethodImplOptions.NoInlining)]
    private THandler Get(IServiceProvider services)
    {
        var handler = services.GetRequiredService<THandler>();
        if (IsSingleton)
        {
            _singleton = handler;
        }

        return handler;
    }
}
