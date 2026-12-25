using VeloMediator;

namespace ModularSample.Kernel;

/// <summary>The project's own result type. VeloMediator only asks for <see cref="IFailureResult{TSelf}"/>.</summary>
public sealed class Result<T> : IFailureResult<Result<T>>
{
    private Result(T? value, Failure? failure) => (Value, Failure) = (value, failure);

    public T? Value { get; }

    public Failure? Failure { get; }

    public static implicit operator Result<T>(T value) => new(value, null);

    static Result<T> IFailureResult<Result<T>>.FromFailure(Failure failure) => new(default, failure);

    public override string ToString() => Failure is null ? $"ok: {Value}" : $"{Failure.Kind}: {Failure.Message}";
}
