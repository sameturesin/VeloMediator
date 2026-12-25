using Microsoft.Extensions.DependencyInjection;
using Proto.Billing;
using Proto.Orders;
using Proto.Shared;
using VeloMediator;

var failures = 0;
void Check(string name, bool ok, object? detail = null) { if (!ok) failures++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} {detail}"); }

ServiceProvider Build() => new ServiceCollection().AddScoped<Trace>().AddTransient<BrokenDependency>().AddMediator(m =>
{
    m.AddModule<OrdersModule>();
    m.AddModule<BillingModule>();
    m.AddBehavior(typeof(LoggingBehavior<,>));
    m.AddBehavior(typeof(AuditBehavior<,>));
    m.AddBehavior(typeof(TransactionBehavior<,>));
}).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

using var provider = Build();
async Task<(T Value, string Steps)> Run<T>(IRequest<T> r, ServiceProvider? p = null)
{
    await using var scope = (p ?? provider).CreateAsyncScope();
    var value = await scope.ServiceProvider.GetRequiredService<ISender>().Send(r);
    return (value, string.Join(">", scope.ServiceProvider.GetRequiredService<Trace>().Steps));
}

var q = await Run(new GetOrder(7));
Check("query, internal handler", q.Value.Value == "order 7" && q.Steps == "log>handler", q.Steps);
var c = await Run(new CancelOrder(7));
Check("command, custom ICommand, struct response, all behaviors", c.Steps == "log>audit>tx>handler", c.Steps);
var i = await Run(new RunInternal());
Check("host behaviors reach an internal message", i.Steps == "log>log>audit>tx>handler", i.Steps);
var n = await Run(new CountOrders());
Check("value type response with an open generic behavior", n.Value == 42 && n.Steps == "log", n.Steps);
Check("second module", (await Run(new GetInvoice(1))).Value.Value == "invoice");

try { await Run(new Broken()); Check("constructor failure surfaces", false); } catch (InvalidOperationException e) { Check("constructor failure surfaces", e.Message == "constructor failed", e.Message); }
Check("other messages keep working", (await Run(new CountOrders())).Value == 42);
Check("failed handler is retried", (await Run(new Broken())).Value == 1);

try { await provider.GetRequiredService<ISender>().Send(new GetOrder(1)); Check("root provider is refused", false); } catch (InvalidOperationException e) { Check("root provider is refused", e.Message.Contains("root service provider")); }

using var second = Build();
await Task.WhenAll(Enumerable.Range(0, 200).Select(x => Task.Run(async () => { var r = await Run(new CancelOrder(x), x % 2 == 0 ? provider : second); if (r.Steps != "log>audit>tx>handler") throw new Exception(r.Steps); })));
Check("two providers in parallel", true);

var fake = new FakeSender();
await new Consumer(fake).Go();
Check("a fake ISender receives the call", fake.Count == 1);
await InterceptedSend.Send<CountOrders, int>(fake, new CountOrders());
Check("a fake ISender receives an intercepted call", fake.Count == 2);
try { await Run(new CancelOrder(-1)); } catch (InvalidOperationException e) { var trace = e.StackTrace!; Check("mediator frames are hidden in the stack trace", !trace.Contains("VeloMediator.") && trace.Contains("CancelOrderHandler"), "\n" + trace); }
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures;

internal sealed class Consumer(ISender sender) { public ValueTask<int> Go() => sender.Send(new CountOrders()); }
internal sealed class FakeSender : ISender { public int Count; public ValueTask<T> Send<T>(IRequest<T> r, CancellationToken ct = default) { Count++; return default; } }
