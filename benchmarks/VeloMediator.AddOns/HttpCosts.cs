using VeloMediator.AspNetCore;

namespace VeloMediator.AddOns;

/// <summary>Turns a result into an HTTP response, including the JSON, without a network.</summary>
internal static class HttpCosts
{
    public sealed record Order(int Id, string Product);

    public static async Task Run()
    {
        var services = new ServiceCollection();
        services.AddLogging(static l => l.ClearProviders()).AddMediatorProblemDetails();
        await using var provider = services.BuildServiceProvider();
        var found = new Result<Order> { Value = new Order(1, "keyboard") };
        var missing = Result<Order>.FromFailure(new Failure(FailureKind.NotFound, "order.missing", "There is no such order."));

        var byHand = await Body(provider, ByHand(missing));
        var byPackage = await Body(provider, missing.ToHttpResult(static r => TypedResults.Ok(r.Value)));
        if (byHand != byPackage)
        {
            throw new InvalidOperationException($"The answers differ, so their times cannot be compared:\n{byHand}\n{byPackage}");
        }

        await Turns.Compare("Success (200)", 500, 300,
            ("By hand", () => Execute(provider, found.Failure is null ? TypedResults.Ok(found.Value) : TypedResults.NotFound())),
            ("VeloMediator.AspNetCore", () => Execute(provider, found.ToHttpResult(static r => TypedResults.Ok(r.Value)))));
        await Turns.Compare("Failure (404, ProblemDetails)", 500, 300,
            ("By hand", () => Execute(provider, ByHand(missing))),
            ("VeloMediator.AspNetCore", () => Execute(provider, missing.ToHttpResult(static r => TypedResults.Ok(r.Value)))));
    }

    private static IResult ByHand(Result<Order> result) => result.Failure is { } f
        ? TypedResults.Problem(f.Message, statusCode: 404, extensions: new Dictionary<string, object?> { ["code"] = f.Code })
        : TypedResults.Ok(result.Value);

    private static async Task<string> Body(IServiceProvider services, IResult result)
    {
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = services, TraceIdentifier = "1" };
        context.Response.Body = body;
        await result.ExecuteAsync(context);
        return System.Text.Encoding.UTF8.GetString(body.ToArray());
    }

    private static Task Execute(IServiceProvider services, IResult result)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = Stream.Null;
        return result.ExecuteAsync(context);
    }
}
