using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VeloMediator.AspNetCore.Tests;

public sealed record Outcome(string? Value, Failure? Failure) : IHasFailure;

[ApiController]
[Route("controller")]
public sealed class FailuresController : ControllerBase
{
    [HttpGet("{kind}")]
    public ActionResult Get(FailureKind kind) => new Outcome(null, HttpTests.Create(kind)).ToActionResult(o => Ok(o.Value));

    [HttpGet]
    public ActionResult Get() => new Outcome("fine", null).ToActionResult(o => Ok(o.Value));
}

/// <summary>MVC brings a writer of its own, and the first one that is registered wins. The answer must not depend on the order.</summary>
public sealed class ControllersFirstTests() : HttpTests(controllersFirst: true);

public sealed class ProblemDetailsFirstTests() : HttpTests(controllersFirst: false);

public abstract class HttpTests(bool controllersFirst) : IAsyncLifetime
{
    private readonly HttpClient _client = new();
    private WebApplication _app = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    internal static Failure Create(FailureKind kind) => new(kind, "the.code", "The text.", kind == FailureKind.Validation || kind == FailureKind.Conflict
        ? [new("Name", "a", "Too short."), new("Name", "b", "Too simple."), new(null, "c", "Not today.")]
        : null);

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrelHttpsConfiguration().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        if (controllersFirst)
        {
            builder.Services.AddControllers().AddApplicationPart(typeof(HttpTests).Assembly);
        }

        builder.Services.AddMediatorProblemDetails().AddControllers().AddApplicationPart(typeof(HttpTests).Assembly);
        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.MapControllers();
        _app.MapGet("/minimal/{kind}", static (FailureKind kind) => new Outcome(null, Create(kind)).ToHttpResult(static o => TypedResults.Ok(o.Value)));
        _app.MapGet("/minimal", static () => new Outcome("fine", null).ToHttpResult(static o => TypedResults.Ok(o.Value)));
        _app.MapGet("/thrown/{kind}", static string (FailureKind kind) => throw new RequestFailedException(Create(kind)));
        _app.MapGet("/events/{good:int}", static (int good) => TypedResults.ServerSentEvents(FailAfter(good)));
        _app.MapGet("/bug", static string () => throw new InvalidOperationException("secret"));
        await _app.StartAsync(Token);
        _client.BaseAddress = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(FailureKind.Validation, HttpStatusCode.BadRequest)]
    [InlineData(FailureKind.Unauthorized, HttpStatusCode.Unauthorized)]
    [InlineData(FailureKind.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData(FailureKind.NotFound, HttpStatusCode.NotFound)]
    [InlineData(FailureKind.Conflict, HttpStatusCode.Conflict)]
    [InlineData(FailureKind.Unavailable, HttpStatusCode.ServiceUnavailable)]
    [InlineData(FailureKind.Unexpected, HttpStatusCode.InternalServerError)]
    public async Task Every_way_gives_the_same_answer(FailureKind kind, HttpStatusCode status)
    {
        var answers = new List<string>();
        foreach (var way in (string[])["minimal", "controller", "thrown"])
        {
            var response = await _client.GetAsync(new Uri($"/{way}/{kind}", UriKind.Relative), Token);
            Assert.Equal(status, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
            var problem = (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>(Token))!;
            Assert.Equal((int)status, problem["status"].GetInt32());
            Assert.Equal(("The text.", "the.code"), (problem["detail"].GetString(), problem["code"].GetString()));
            Assert.False(string.IsNullOrEmpty(problem["title"].GetString()));
            Assert.Equal(kind is FailureKind.Validation or FailureKind.Conflict, problem.ContainsKey("errors"));
            Assert.True(problem.Remove("traceId"), way);
            answers.Add(JsonSerializer.Serialize(problem.OrderBy(static p => p.Key, StringComparer.Ordinal)));
        }

        Assert.Single(answers.Distinct());
    }

    [Fact]
    public async Task Problems_are_grouped_by_property()
    {
        var problem = await _client.GetFromJsonAsync<JsonElement>("/minimal", Token);
        Assert.Equal("fine", problem.GetString());
        var response = await _client.GetAsync(new Uri("/minimal/Validation", UriKind.Relative), Token);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("errors");
        Assert.Equal(["Too short.", "Too simple."], errors.GetProperty("Name").EnumerateArray().Select(static e => e.GetString()));
        Assert.Equal("Not today.", errors.GetProperty("")[0].GetString());
    }

    // The guide about server-sent events says so.
    [Fact]
    public async Task A_stream_that_is_refused_before_its_first_event_is_a_normal_answer()
    {
        var refused = await _client.GetAsync(new Uri("/events/0", UriKind.Relative), Token);
        Assert.Equal((HttpStatusCode.Forbidden, "application/problem+json"), (refused.StatusCode, refused.Content.Headers.ContentType!.MediaType));
        using var broken = await _client.GetAsync(new Uri("/events/1", UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, Token);
        Assert.Equal((HttpStatusCode.OK, "text/event-stream"), (broken.StatusCode, broken.Content.Headers.ContentType!.MediaType));
        await Assert.ThrowsAnyAsync<Exception>(() => broken.Content.ReadAsStringAsync(Token));
    }

    private static async IAsyncEnumerable<int> FailAfter(int good)
    {
        for (var i = 0; i < good; i++)
        {
            yield return i;
        }

        await Task.Yield();
        throw new RequestFailedException(Create(FailureKind.Forbidden));
    }

    [Fact]
    public async Task A_success_of_a_controller_is_left_alone()
        => Assert.Equal("fine", await _client.GetStringAsync(new Uri("/controller", UriKind.Relative), Token));

    [Fact]
    public async Task Other_exceptions_stay_status_500_without_their_text()
    {
        var response = await _client.GetAsync(new Uri("/bug", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public void The_status_code_can_be_chosen()
    {
        Assert.Equal(422, Create(FailureKind.Conflict).ToProblemDetails(422).Status);
        Assert.Equal(409, Create(FailureKind.Conflict).ToActionResult().StatusCode);
    }
}
