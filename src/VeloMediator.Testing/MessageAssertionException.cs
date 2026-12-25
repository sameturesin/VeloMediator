namespace VeloMediator.Testing;

/// <summary>An expectation about messages was not met. Every test framework reports it as a failed test.</summary>
/// <param name="message">What was expected, and what happened.</param>
#pragma warning disable CA1032 // Only this library creates it.
public sealed class MessageAssertionException(string message) : Exception(message);
#pragma warning restore CA1032
