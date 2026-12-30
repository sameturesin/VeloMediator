using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;
using VeloMediator.EntityFrameworkCore.TestApp;

[assembly: AssemblyFixture(typeof(VeloMediator.EntityFrameworkCore.Tests.Databases))]

namespace VeloMediator.EntityFrameworkCore.Tests;

public enum Server
{
    SqlServer,
    PostgreSql,
}

/// <summary>
/// Real servers in containers, once for all tests. Without Docker the tests fail; they are never skipped. To use servers that are already
/// running, set VELOMEDIATOR_TEST_SQLSERVER and VELOMEDIATOR_TEST_POSTGRESQL to their connection strings.
/// </summary>
public sealed class Databases : IAsyncLifetime
{
    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private readonly PostgreSqlContainer _postgreSql = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=300").Build();
    private string? _sqlServerConnection = Environment.GetEnvironmentVariable("VELOMEDIATOR_TEST_SQLSERVER");
    private string? _postgreSqlConnection = Environment.GetEnvironmentVariable("VELOMEDIATOR_TEST_POSTGRESQL");

    public async ValueTask InitializeAsync()
        => await Task.WhenAll(
            _sqlServerConnection is null ? Start(_sqlServer, c => _sqlServerConnection = c.GetConnectionString()) : Task.CompletedTask,
            _postgreSqlConnection is null ? Start(_postgreSql, c => _postgreSqlConnection = c.GetConnectionString()) : Task.CompletedTask);

    public async ValueTask DisposeAsync()
    {
        await _sqlServer.DisposeAsync();
        await _postgreSql.DisposeAsync();
    }

    /// <summary>A new, empty database for one test.</summary>
    public async Task<string> Create(Server server)
    {
        var name = $"test_{Guid.NewGuid():N}";
        var connection = server == Server.SqlServer
            ? new SqlConnectionStringBuilder(_sqlServerConnection) { InitialCatalog = name, TrustServerCertificate = true }.ConnectionString
            : new NpgsqlConnectionStringBuilder(_postgreSqlConnection) { Database = name, MaxPoolSize = 30 }.ConnectionString;
        using var app = ShopApp.Create(server.ToString(), connection);
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ShopContext>().Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    private static async Task Start<T>(T container, Action<T> started)
        where T : DotNet.Testcontainers.Containers.IContainer
    {
        await container.StartAsync();
        started(container);
    }
}

/// <summary>One running application and its database.</summary>
internal sealed class Shop(IHost host, Server server, string connection, Logs logs) : IAsyncDisposable
{
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public Script Script => host.Services.GetRequiredService<Script>();

    public IServiceProvider Services => host.Services;

    public IHost Host => host;

    public Server Server => server;

    public string Connection => connection;

    public Logs Logs => logs;

    public static async Task<Shop> Create(Databases databases, Server server, Action<MediatorDatabaseOptions>? database = null, Action<DbContextOptionsBuilder>? context = null, bool withTransactions = true, Action<IServiceCollection>? services = null)
        => Open(server, await databases.Create(server), database, context, withTransactions, services);

    /// <summary>Another process on the same database, as far as the package can tell.</summary>
    public static Shop Open(Server server, string connection, Action<MediatorDatabaseOptions>? database = null, Action<DbContextOptionsBuilder>? context = null, bool withTransactions = true, Action<IServiceCollection>? services = null)
    {
        var logs = new Logs();
        return new(ShopApp.Create(server.ToString(), connection, database, context, s =>
        {
            s.AddSingleton<ILoggerProvider>(logs);
            services?.Invoke(s);
        }, withTransactions), server, connection, logs);
    }

    public Task Start() => host.StartAsync(Token);

    public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, string? user = "ada", CancellationToken? cancellationToken = null)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().UserId = user;
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, cancellationToken ?? Token);
    }

    public async Task<T> Read<T>(Func<ShopContext, Task<T>> read)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<ShopContext>());
    }

    public Task<int> Orders() => Read(static db => db.Orders.CountAsync(Token));

    public Task<string[]> Notes() => Read(static db => db.Notes.Select(static n => n.Text).OrderBy(static t => t).ToArrayAsync(Token));

    public Task<OutboxEntry[]> Outbox() => Read(static db => db.Outbox.AsNoTracking().OrderBy(static e => e.CreatedAt).ToArrayAsync(Token));

    public static async Task Until(Func<Task<bool>> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, "It did not happen within 30 seconds.");
            await Task.Delay(30, Token);
        }
    }

    /// <summary>Cuts the connection of the context on the server, as a failover does.</summary>
    public async Task Kill(ShopContext db)
    {
        var id = await db.Database.SqlQueryRaw<int>(server == Server.SqlServer ? "SELECT CAST(@@SPID AS int) AS Value" : "SELECT pg_backend_pid() AS \"Value\"").SingleAsync(Token);
        await Read(async other =>
        {
#pragma warning disable EF1002 // A number.
            await other.Database.ExecuteSqlRawAsync(server == Server.SqlServer ? $"KILL {id}" : $"SELECT pg_terminate_backend({id})", Token);
#pragma warning restore EF1002
            return 0;
        });
        await Task.Delay(100, Token);
    }

    public async ValueTask DisposeAsync()
    {
        await host.StopAsync(CancellationToken.None);
        host.Dispose();
    }
}

internal sealed class Logs : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _entries = [];

    /// <summary>What the workers have logged.</summary>
    public string[] Entries => [.. _entries];

    public ILogger CreateLogger(string categoryName)
        => categoryName is "VeloMediator.Outbox" or "VeloMediator.Recurring" ? new Logger(_entries) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public void Dispose()
    {
    }

    private sealed class Logger(System.Collections.Concurrent.ConcurrentQueue<string> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => entries.Enqueue($"{logLevel} {formatter(state, exception)}");
    }
}
