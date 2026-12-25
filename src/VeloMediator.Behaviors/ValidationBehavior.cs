using FluentValidation;
using FluentValidation.Results;

namespace VeloMediator.Behaviors;

/// <summary>
/// Runs all FluentValidation validators of a request, one after the other, because they may share a <c>DbContext</c>. An invalid
/// request never reaches its handler. Only findings with the severity <see cref="Severity.Error"/> count.
/// </summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="validators">The validators of this request in the container. There may be none.</param>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>The <see cref="Failure.Code"/> of an invalid request.</summary>
#pragma warning disable CA1000 // Next to the behavior is where people look for it.
    public const string Code = "validation";
#pragma warning restore CA1000

    /// <inheritdoc />
    public ValueTask<TResponse> Handle(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
        => validators is ICollection<IValidator<TRequest>> { Count: 0 } ? next.Invoke(request, cancellationToken) : Validate(request, next, cancellationToken);

    private async ValueTask<TResponse> Validate(TRequest request, RequestPipeline<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        List<FailureDetail>? problems = null;
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            foreach (var finding in result.Errors)
            {
                if (finding.Severity == Severity.Error)
                {
                    (problems ??= []).Add(ToDetail(finding));
                }
            }
        }

        return problems is null
            ? await next.Invoke(request, cancellationToken).ConfigureAwait(false)
            : next.Fail(new Failure(FailureKind.Validation, Code, "The request is not valid.", problems));
    }

    private static FailureDetail ToDetail(ValidationFailure finding)
        => new(string.IsNullOrEmpty(finding.PropertyName) ? null : finding.PropertyName, finding.ErrorCode ?? Code, finding.ErrorMessage);
}
