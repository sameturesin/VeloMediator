# Performance

You need to do nothing. The defaults are the fast ones for an application with scoped services, and a request that touches a database takes thousands of times longer than the mediator. [The measurements](../benchmarks/preview-2.md) show how it compares with other libraries, and [newer ones](../benchmarks/preview-4.md) compare the current code with the version before. [What the newer features cost](../benchmarks/features.md) has its own page.

If you have a path that runs millions of times without any I/O, there are two things that you can do, and one that already happens.

## 1. Singletons where nothing is scoped

```csharp
[HandlerLifetime(Lifetime.Singleton)]
internal sealed class ConvertUnitsHandler : IRequestHandler<ConvertUnits, double> { ... }

m.AddBehavior(typeof(MetricsBehavior<,>), ServiceLifetime.Singleton);
```

When the handler and all behaviors of a message are singletons, a synchronous send allocates nothing. The container is no longer asked, and the message can be sent without a scope. A singleton that takes a `DbContext` is a build error ([VMED014](../diagnostics/VMED014.md)).

## 2. No scoped behaviors without need

A transient behavior is cheaper than a scoped one, because the container does not have to remember it. That is why transient is the default. Choose scoped only for a behavior that keeps state between two sends in one scope.

## 3. Interceptors: on in release builds

In optimized builds the compiler replaces the calls of `Send` and `Publish` with a shorter path. You do nothing for it, and your code does not change. It is shortest when the compiler knows the type of the message, as in `sender.Send(new PlaceOrder("keyboard"))`. A call with a variable of the type `IRequest<T>`, or inside of a generic method of yours, gains nearly as much. Only calls with an `object` stay as they are. Fakes and mocks in tests still receive every call.

Debug builds do not do this, so "Step into" shows every step. To decide for all builds of a project:

```xml
<PropertyGroup>
  <VeloMediatorInterceptors>false</VeloMediatorInterceptors>
</PropertyGroup>
```

## Measure your own case

A handler that is slow inside does not become faster here. Look at the [traces](observing.md) first: they show how long each message really takes.
