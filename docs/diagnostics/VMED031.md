# VMED031: Failure of a result type is hidden

`IFailureResult<TSelf>` lets a behavior create a failure. `IHasFailure` lets a behavior see one. With only the first, a failed query would be cached and a failed command would be logged as a success.

```csharp
public sealed class Result<T> : IFailureResult<Result<T>> // VMED031
{
    public Failure? Failure { get; }
    // ...
}
```

## How to fix it

Implement both. If the property has another name, implement the interface explicitly: `Failure? IHasFailure.Failure => Error;`

```csharp
public sealed class Result<T> : IFailureResult<Result<T>>, IHasFailure
{
    public Failure? Failure { get; }
    // ...
}
```
