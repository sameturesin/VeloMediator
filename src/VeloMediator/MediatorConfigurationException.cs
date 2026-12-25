namespace VeloMediator;

/// <summary>The mediator was set up incorrectly, for example a request has no registered handler.</summary>
public class MediatorConfigurationException : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    public MediatorConfigurationException()
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">What is wrong and how to fix it.</param>
    public MediatorConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">What is wrong and how to fix it.</param>
    /// <param name="innerException">The cause.</param>
    public MediatorConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
