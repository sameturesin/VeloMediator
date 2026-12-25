using Microsoft.Extensions.DependencyInjection;

namespace VeloMediator.EntityFrameworkCore.Internal;

internal static class DatabaseServices
{
    public static Database Find(IServiceProvider services, Type message)
        => (services.GetService<DatabaseCatalog>() ?? throw new InvalidOperationException("Call services.AddMediatorDatabase<TContext>() to say which DbContext the commands use.")).Get(message);
}
