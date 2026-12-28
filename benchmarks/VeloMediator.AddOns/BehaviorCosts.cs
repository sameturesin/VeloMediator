using System.Diagnostics;
using FluentValidation;
using Microsoft.Extensions.Caching.Hybrid;
using Polly;
using VeloMediator.Behaviors;

namespace VeloMediator.AddOns;

/// <summary>One scoped request whose handler returns at once, with one ready-made behavior and with the same work written around the call.</summary>
internal static partial class BehaviorCosts
{
    private const int Operations = 500;
    private const int Rounds = 300;

    private static readonly Plain s_plain = new("keyboard");
    private static readonly Guarded s_guarded = new("keyboard");
    private static readonly PlainQuery s_plainQuery = new(1);
    private static readonly Stored s_stored = new(1);

    private static readonly ResiliencePipeline s_pipeline = new ResiliencePipelineBuilder()
        .AddTimeout(TimeSpan.FromSeconds(30))
        .AddRetry(new() { MaxRetryAttempts = 2, BackoffType = DelayBackoffType.Exponential, UseJitter = true, ShouldHandle = new PredicateBuilder().Handle<TimeoutException>() })
        .Build();

    public static async Task Run()
    {
        var none = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>()));
        var logging = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(LoggingBehavior<,>))));
        var audit = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(AuditBehavior<,>))));
        var validation = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(ValidationBehavior<,>))));
        var authorization = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(AuthorizationBehavior<,>))));
        var caching = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(CachingBehavior<,>))));
        var resilience = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>().AddBehavior(typeof(ResilienceBehavior<,>))));
        var all = Build(static s => s.AddMediator(static m => m.AddModule<AddOnsModule>()
            .AddBehavior(typeof(LoggingBehavior<,>)).AddBehavior(typeof(AuditBehavior<,>)).AddBehavior(typeof(ValidationBehavior<,>))
            .AddBehavior(typeof(AuthorizationBehavior<,>)).AddBehavior(typeof(CachingBehavior<,>)).AddBehavior(typeof(ResilienceBehavior<,>))));

        await Compare("Logging", ("No behavior", () => Send(none, s_plain)), ("By hand", () => LogByHand(none)), ("VeloMediator.Behaviors", () => Send(logging, s_plain)));
        await Compare("Audit", ("No behavior", () => Send(none, s_plain)), ("By hand", () => AuditByHand(none)), ("VeloMediator.Behaviors", () => Send(audit, s_plain)));
        await Compare("Validation", ("No behavior", () => Send(none, s_plain)), ("By hand", () => ValidateByHand(none)), ("VeloMediator.Behaviors", () => Send(validation, s_plain)));
        await Compare("Authorization", ("No behavior", () => Send(none, s_guarded)), ("By hand", () => AuthorizeByHand(none)), ("VeloMediator.Behaviors", () => Send(authorization, s_guarded)));
        await Compare("Caching, response found", ("No behavior", () => Send(none, s_stored)), ("By hand", () => CacheByHand(none)), ("VeloMediator.Behaviors", () => Send(caching, s_stored)));
        await Compare("Timeout and retries, query", ("No behavior", () => Send(none, s_plainQuery)), ("By hand", () => RetryByHand(none)), ("VeloMediator.Behaviors", () => Send(resilience, s_plainQuery)));
        await Compare("All six, command", ("No behavior", () => Send(none, s_guarded)), ("VeloMediator.Behaviors", () => Send(all, s_guarded)));
        await Compare("All six, query found in the cache", ("No behavior", () => Send(none, s_stored)), ("VeloMediator.Behaviors", () => Send(all, s_stored)));
    }

    private static Task Compare(string scenario, params (string, Func<Task>)[] contenders) => Turns.Compare(scenario, Operations, Rounds, contenders);

    private static ServiceProvider Build(Action<IServiceCollection> addMediator)
    {
        var services = new ServiceCollection();
        services.AddLogging(static l => l.ClearProviders().AddProvider(new NoLog()));
        services.AddHybridCache();
        services.AddScoped<IValidator<Plain>, PlainValidator>();
        services.AddScoped<IValidator<Guarded>, GuardedValidator>();
        services.AddScoped<IPermissionChecker, Everything>();
        services.AddScoped<IRequestUser, OneUser>();
        services.AddSingleton<IAuditWriter, NoAudit>();
        addMediator(services);
        return services.BuildServiceProvider();
    }

    private static async Task Send<T>(ServiceProvider provider, IRequest<T> request)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }

    private static async Task LogByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Plain>>();
        var start = Stopwatch.GetTimestamp();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(s_plain);
        if (result.Failure is null)
        {
            LogDone(logger, nameof(Plain), Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    private static async Task AuditByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditWriter>();
        var user = scope.ServiceProvider.GetRequiredService<IRequestUser>();
        var (at, start) = (DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(s_plain);
        await writer.Write(new AuditEntry(nameof(Plain), user.UserId, user.GroupId, at, Stopwatch.GetElapsedTime(start), result.Failure is null ? AuditOutcome.Succeeded : AuditOutcome.Failed, result.Failure?.Code, Activity.Current?.TraceId.ToString()), default);
    }

    private static async Task ValidateByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var checkedRequest = await scope.ServiceProvider.GetRequiredService<IValidator<Plain>>().ValidateAsync(s_plain);
        if (checkedRequest.IsValid)
        {
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(s_plain);
        }
    }

    private static async Task AuthorizeByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<IPermissionChecker>().Check("orders.place", s_guarded, default) == PermissionResult.Granted)
        {
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(s_guarded);
        }
    }

    private static async Task CacheByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<HybridCache>().GetOrCreateAsync(
            $"stored:{s_stored.Page}", scope.ServiceProvider, static async (services, ct) => await services.GetRequiredService<ISender>().Send(s_stored, ct));
    }

    private static async Task RetryByHand(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await s_pipeline.ExecuteAsync(static async (services, ct) => await services.GetRequiredService<ISender>().Send(s_plainQuery, ct), scope.ServiceProvider);
    }

    [LoggerMessage(1, LogLevel.Information, "{Request} succeeded in {Milliseconds:0.0} ms")]
    private static partial void LogDone(ILogger logger, string request, double milliseconds);
}
