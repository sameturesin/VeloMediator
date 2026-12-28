# Performance

You need to do nothing. The defaults are the fast ones for an application with scoped services, and a request that touches a database takes thousands of times longer than the mediator. [The measurements](../benchmarks/preview-2.md) show how it compares with other libraries.

If you have a path that runs millions of times without any I/O, there are three switches.

## 1. Singletons where nothing is scoped

```csharp
[HandlerLifetime(Lifetime.Singleton)]
internal sealed class ConvertUnitsHandler : IRequestHandler<ConvertUnits, double> { ... }

m.AddBehavior(typeof(MetricsBehavior<,>), ServiceLifetime.Singleton);
```

When the handler and all behaviors of a message are singletons, a synchronous send allocates nothing. The container is no longer asked, and the message can be sent without a scope. A singleton that takes a `DbContext` is a build error ([VMED014](../diagnostics/VMED014.md)).

## 2. No scoped behaviors without need

A transient behavior is cheaper than a scoped one, because the container does not have to remember it. That is why transient is the default. Choose scoped only for a behavior that keeps state between two sends in one scope.

## 3. Interceptors

```xml
<PropertyGroup>
  <VeloMediatorInterceptors>true</VeloMediatorInterceptors>
</PropertyGroup>
```

The compiler then replaces the calls of `Send` and `Publish` in this project with a shorter path. Your code does not change. It applies when the compiler knows the exact type of the message: a sealed class or record, or a struct. All other calls work as before.

It is off by default, because it saves only nanoseconds and "Step into" then shows one more generated method. Fakes in tests still receive every call.

## Measure your own case

A handler that is slow inside does not become faster here. Look at the [traces](observing.md) first: they show how long each message really takes.
