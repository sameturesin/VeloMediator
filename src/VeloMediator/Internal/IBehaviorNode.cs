using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.Internal;

/// <summary>What the builder needs to know about a pipeline step of any kind of message.</summary>
internal interface IBehaviorNode
{
    ServiceLifetime Lifetime { get; }

    /// <summary>The closed type of the behavior.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    Type BehaviorType { get; }
}
