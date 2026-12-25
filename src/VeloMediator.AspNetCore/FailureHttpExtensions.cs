using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace VeloMediator.AspNetCore;

/// <summary>Turns a <see cref="Failure"/> into an HTTP response.</summary>
public static class FailureHttpExtensions
{
    /// <summary>
    /// Describes the failure as RFC 9457 does. The message becomes <c>detail</c>, the code becomes <c>code</c>, and the single problems
    /// become <c>errors</c>, in the same shape that ASP.NET Core uses for its own validation.
    /// </summary>
    /// <param name="failure">The failure. Its texts are sent to the client.</param>
    /// <param name="statusCode">The status code, or null to choose it by <see cref="Failure.Kind"/>.</param>
    /// <returns>The description.</returns>
    public static ProblemDetails ToProblemDetails(this Failure failure, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var problem = new ProblemDetails
        {
            Status = statusCode ?? StatusOf(failure.Kind),
            Title = failure.Kind == FailureKind.Validation ? "One or more validation errors occurred." : null, // null: the text of the status code
            Detail = failure.Message,
            Extensions = { ["code"] = failure.Code },
        };
        if (failure.Details is { Count: > 0 } details)
        {
            // HttpValidationProblemDetails has a property for this, but the writer of MVC copies only the extensions. As JSON, the
            // value needs no reflection when it is written.
            var errors = details.GroupBy(static d => d.Member ?? "").ToDictionary(static g => g.Key, static g => g.Select(static d => d.Message).ToArray());
            problem.Extensions["errors"] = JsonSerializer.SerializeToElement(errors, ErrorsContext.Default.DictionaryStringStringArray);
        }

        return problem;
    }

    /// <summary>The response for a minimal API.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>The response.</returns>
    public static ProblemHttpResult ToHttpResult(this Failure failure) => TypedResults.Problem(failure.ToProblemDetails());

    /// <summary>The response for a minimal API: the failure, or what <paramref name="success"/> makes of the response.</summary>
    /// <typeparam name="TResponse">Your result type.</typeparam>
    /// <param name="response">The response of the request.</param>
    /// <param name="success">Called only when the request succeeded.</param>
    /// <returns>The response.</returns>
    public static IResult ToHttpResult<TResponse>(this TResponse response, Func<TResponse, IResult> success)
        where TResponse : IHasFailure
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(success);
        return response.Failure is { } failure ? failure.ToHttpResult() : success(response);
    }

    /// <summary>The response for a controller. It looks the same to the client as that of <see cref="ToHttpResult(Failure)"/>.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>The response.</returns>
    public static ObjectResult ToActionResult(this Failure failure) => new FailureActionResult(failure.ToProblemDetails());

    /// <summary>The response for a controller: the failure, or what <paramref name="success"/> makes of the response.</summary>
    /// <typeparam name="TResponse">Your result type.</typeparam>
    /// <param name="response">The response of the request.</param>
    /// <param name="success">Called only when the request succeeded.</param>
    /// <returns>The response.</returns>
    public static ActionResult ToActionResult<TResponse>(this TResponse response, Func<TResponse, ActionResult> success)
        where TResponse : IHasFailure
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(success);
        return response.Failure is { } failure ? failure.ToActionResult() : success(response);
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

    /// <summary>MVC would write the details without the trace id and the customizations of the application, so the writer of minimal APIs is used.</summary>
    private sealed class FailureActionResult : ObjectResult
    {
        private readonly ProblemDetails _problem;

        public FailureActionResult(ProblemDetails problem)
            : base(problem) => (_problem, StatusCode) = (problem, problem.Status);

        public override Task ExecuteResultAsync(ActionContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return TypedResults.Problem(_problem).ExecuteAsync(context.HttpContext);
        }
    }
}

[JsonSerializable(typeof(Dictionary<string, string[]>))]
internal sealed partial class ErrorsContext : JsonSerializerContext;
