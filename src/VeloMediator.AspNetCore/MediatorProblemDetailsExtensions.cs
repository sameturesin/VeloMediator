using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.AspNetCore;

/// <summary>Registers the response for a <see cref="RequestFailedException"/>.</summary>
public static class MediatorProblemDetailsExtensions
{
    /// <summary>
    /// Answers a <see cref="RequestFailedException"/> that nobody caught with the ProblemDetails of its failure, instead of status 500.
    /// Requests whose response type cannot hold a failure end this way. Needs <c>app.UseExceptionHandler()</c>.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddMediatorProblemDetails(this IServiceCollection services)
        => services.AddProblemDetails().AddExceptionHandler<RequestFailedHandler>();

    private sealed class RequestFailedHandler(IProblemDetailsService writer) : IExceptionHandler
    {
        public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            if (exception is not RequestFailedException { Failure: var failure })
            {
                return new(false);
            }

            var problem = failure.ToProblemDetails();
            httpContext.Response.StatusCode = problem.Status!.Value;
            return writer.TryWriteAsync(new() { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
        }
    }
}
