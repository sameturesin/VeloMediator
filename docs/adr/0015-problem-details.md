# ADR 0015: Failures as ProblemDetails

Status: accepted, implemented in Stage 4

- A separate package, so that the core does not need ASP.NET Core.
- `errors` is written as an extension, not with `HttpValidationProblemDetails`. If `AddControllers` is called first, the writer of MVC answers for minimal APIs too, and it copies only the extensions. The tests run with both orders of registration.
- The controller helper returns an `ObjectResult`, which is easy to test, but writes through the same code as a minimal API. Both answers are identical, including the trace id and the customizations of the application.
- There is no option for the mapping of kinds to status codes. The single exception uses `ToProblemDetails(statusCode)`.
