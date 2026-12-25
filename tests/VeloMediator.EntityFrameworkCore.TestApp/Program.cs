using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VeloMediator;
using VeloMediator.Behaviors;
using VeloMediator.EntityFrameworkCore;
using VeloMediator.EntityFrameworkCore.TestApp;

// Usage: TestApp <SqlServer|PostgreSql> <connection string> <where to crash>
using var app = ShopApp.Create(args[0], args[1], configureDatabase: static o => o.Lease = TimeSpan.FromSeconds(3), configureContext: o =>
{
    if (args[2] == "after-commit")
    {
        o.AddInterceptors(new CrashAfterCommit());
    }
});
var script = app.Services.GetRequiredService<Script>();
if (args[2] == "during-delivery")
{
    await app.StartAsync();
    script.Mail = static async (e, db, ct) =>
    {
        db.Notes.Add(new Note { Text = $"mail {e.Product}" });
        await db.SaveChangesAsync(ct);
        Crash.Now();
    };
}

script.Work = async (_, db, _, ct) =>
{
    db.Orders.Add(new Order { Product = "pen" }.Raise(new OrderConfirmed("pen")));
    await db.SaveChangesAsync(ct);
    if (args[2] == "before-commit")
    {
        Crash.Now();
    }

    return 1;
};
await using var scope = app.Services.CreateAsyncScope();
await scope.ServiceProvider.GetRequiredService<ISender>().Send(new Work("x"));
await Task.Delay(TimeSpan.FromSeconds(30));
return 1; // it should have crashed

internal static class Crash
{
    /// <summary>No finally block and no shutdown code runs, as in a power failure.</summary>
    public static void Now()
    {
        Process.GetCurrentProcess().Kill();
        Thread.Sleep(Timeout.Infinite);
    }
}

internal sealed class CrashAfterCommit : DbTransactionInterceptor
{
    public override Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Crash.Now();
        return Task.CompletedTask;
    }
}

namespace VeloMediator.EntityFrameworkCore.TestApp
{
    public static class ShopApp
    {
        public static IHost Create(
            string provider,
            string connection,
            Action<MediatorDatabaseOptions>? configureDatabase = null,
            Action<DbContextOptionsBuilder>? configureContext = null,
            Action<IServiceCollection>? configureServices = null,
            bool withTransactions = true)
        {
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
            builder.Services.AddLogging(static l => l.SetMinimumLevel(LogLevel.Information));
            builder.Services.AddSingleton<Script>().AddScoped<CurrentUser>().AddScoped<IRequestUser>(static p => p.GetRequiredService<CurrentUser>());
            builder.Services.AddDbContext<ShopContext>(o =>
            {
                // 0 is the number that SqlClient uses for a session that was killed. EF Core does not call it transient by itself.
                _ = provider == "SqlServer" ? o.UseSqlServer(connection, static s => s.EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(100), [0])) : o.UseNpgsql(connection, static s => s.EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(100), null));
                configureContext?.Invoke(o);
            });
            builder.Services.AddMediatorDatabase<ShopContext>(o =>
            {
                o.PollingInterval = TimeSpan.FromMilliseconds(100);
                o.RetryDelay = TimeSpan.FromMilliseconds(50);
                configureDatabase?.Invoke(o);
            });
            if (withTransactions)
            {
                builder.Services.AddMediator(static m => m.AddModule<ShopModule>().AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(IdempotencyBehavior<,>)));
            }
            else
            {
                builder.Services.AddMediator(static m => m.AddModule<ShopModule>().AddBehavior(typeof(IdempotencyBehavior<,>)));
            }

            configureServices?.Invoke(builder.Services);
            return builder.Build();
        }
    }
}
