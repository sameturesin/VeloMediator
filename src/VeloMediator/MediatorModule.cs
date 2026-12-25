using System.ComponentModel;

namespace VeloMediator;

/// <summary>
/// Marks the class that registers the handlers of its project. Declare one <see langword="partial"/> class in each project
/// that has handlers and pass it to <see cref="MediatorBuilder.AddModule{TModule}"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class MediatorModuleAttribute : Attribute;

/// <summary>Implemented by the generator on classes marked with <see cref="MediatorModuleAttribute"/>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IMediatorModule
{
    /// <summary>Registers the handlers of the project.</summary>
    /// <param name="builder">The builder.</param>
    static abstract void Register(MediatorBuilder builder);
}
