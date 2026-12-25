using Microsoft.AspNetCore.Mvc;
using Shop.Kernel;
using VeloMediator;

namespace Shop.Api;

/// <summary>The only place that knows how a failure looks in HTTP.</summary>
internal static class ResultExtensions
{
    public static ActionResult<T> ToActionResult<T>(this Result<T> result, ControllerBase controller)
        => result.Failure is { } failure ? Problem(failure, controller)
            : result.Value is Unit ? controller.NoContent()
            : controller.Ok(result.Value);

    public static ObjectResult Problem(Failure failure, ControllerBase controller)
    {
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(controller.HttpContext, StatusOf(failure.Kind), detail: failure.Message);
        problem.Extensions["code"] = failure.Code;
        if (failure.Details is { Count: > 0 } details)
        {
            problem.Extensions["errors"] = details;
        }

        return new ObjectResult(problem) { StatusCode = problem.Status };
    }

    private static int StatusOf(FailureKind kind) => kind switch
    {
        FailureKind.Validation => StatusCodes.Status400BadRequest,
        FailureKind.Unauthorized => StatusCodes.Status401Unauthorized,
        FailureKind.Forbidden => StatusCodes.Status403Forbidden,
        FailureKind.NotFound => StatusCodes.Status404NotFound,
        FailureKind.Conflict => StatusCodes.Status409Conflict,
        FailureKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };
}
