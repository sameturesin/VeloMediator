using Microsoft.Extensions.DependencyInjection;
using Proto.Orders;
using Proto.Shared;
using VeloMediator;

// The same module as HostA with another composition: no logging, transaction outside audit.
using var provider = new ServiceCollection().AddScoped<Trace>().AddTransient<BrokenDependency>().AddMediator(m => m
    .AddModule<OrdersModule>().AddBehavior(typeof(TransactionBehavior<,>)).AddBehavior(typeof(AuditBehavior<,>))).BuildServiceProvider();
using var scope = provider.CreateScope();
await scope.ServiceProvider.GetRequiredService<ISender>().Send(new CancelOrder(1));
var steps = string.Join(">", scope.ServiceProvider.GetRequiredService<Trace>().Steps);
Console.WriteLine(steps);
return steps == "tx>audit>handler" ? 0 : 1;
