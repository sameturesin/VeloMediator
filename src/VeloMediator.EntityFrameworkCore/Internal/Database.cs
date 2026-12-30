using System.Reflection;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.EntityFrameworkCore.Internal;

/// <summary>One registered context type with its settings.</summary>
internal abstract class Database(MediatorDatabaseOptions options, IServiceProvider root)
{
    /// <summary>The provider of the application. Never resolve a scoped service from it.</summary>
    public IServiceProvider Root => root;

    public MediatorDatabaseOptions Options => options;

    /// <summary>Wakes the worker of this process.</summary>
    public WakeUp WakeUp { get; } = new();

    public abstract SaveInterceptor Interceptor { get; }

    public abstract Type ContextType { get; }

    public abstract DbContext Resolve(IServiceProvider scope);
}

internal sealed class Database<TContext> : Database
    where TContext : DbContext
{
    public Database(MediatorDatabaseOptions options, IServiceProvider root)
        : base(options, root) => Interceptor = new SaveInterceptor(this);

    public override SaveInterceptor Interceptor { get; }

    public override Type ContextType => typeof(TContext);

    public override DbContext Resolve(IServiceProvider scope) => scope.GetRequiredService<TContext>();
}

/// <summary>Finds the context that belongs to a command or a handler.</summary>
internal sealed class DatabaseCatalog(IEnumerable<Database> databases)
{
    private readonly Database[] _databases = [.. databases];

    public Database? Find(Assembly assembly) => _databases.Length == 1 ? _databases[0] : Array.Find(_databases, d => d.Options.Assemblies.Contains(assembly));

    public Database Get(Type message) => Find(message.Assembly) ?? throw new InvalidOperationException(
        $"'{message}' could use {string.Join(" or ", _databases.Select(static d => d.ContextType.Name))}. Choose one with AddMediatorDatabase<...>(o => o.ForProjectOf<...>()).");
}

/// <summary>A signal that is remembered until somebody waits for it. Several signals count as one.</summary>
internal sealed class WakeUp
{
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Set() => _signal.Writer.TryWrite(true);

    /// <summary>Returns after a signal or after the time limit.</summary>
    public async Task Wait(TimeSpan limit, CancellationToken cancellationToken)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(limit);
        await ((Task)_signal.Reader.ReadAsync(source.Token).AsTask()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
