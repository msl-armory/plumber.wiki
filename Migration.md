# Migration

Major-version migrations for Plumber, newest first. Each major version adds a section; earlier sections remain for reference.

## v5.x to v6.x

v6 makes the response type non-nullable and unifies the request/response generic constraints. The changes are source-breaking for code that relied on the nullable response or supplied a nullable type argument; most pipelines compile unchanged, and any that don't are caught by the compiler.

### `Response` and `InvokeAsync` are non-nullable

`RequestContext<TRequest, TResponse>.Response` is now `TResponse` (was `TResponse?`), and `RequestHandler.InvokeAsync` / `PlumberApplicationFactory.InvokeAsync` return `Task<TResponse>` (was `Task<TResponse?>`). `TResponse` is constrained `notnull`, mirroring `TRequest`.

Callers that null-checked or null-forgave the result can drop the ceremony:

```csharp
// v5
TResponse? response = await handler.InvokeAsync(request);
Use(response!);                 // null-forgiving, or
if (response is not null) { /* ... */ }
```

```csharp
// v6 — the response type is non-nullable
TResponse response = await handler.InvokeAsync(request);
Use(response);
```

There is no runtime guard forcing middleware to assign `context.Response`. The contract is non-null by type; a reference-type pipeline that returns without setting `Response` yields `default` (null) typed as non-null. Keep a defensive guard at an external boundary if an unset response would be catastrophic — but the right fix is to ensure your terminal middleware always assigns `Response` (use [`Unit`](Request-Lifecycle#pipelines-with-no-response-unit) for pipelines that genuinely produce nothing).

If you declared a nullable response type argument, drop the `?`:

```csharp
// v5
RequestHandlerBuilder.Create<MyRequest, MyResponse?>();
```

```csharp
// v6 — TResponse : notnull rejects a nullable type argument
RequestHandlerBuilder.Create<MyRequest, MyResponse>();
```

### Diagnostics and Serilog extensions accept value-type requests

The `MSL.Plumber.Diagnostics` and `MSL.Plumber.Serilog.Extensions` extension methods constrained `TRequest : class` through v5, which blocked value-type requests (e.g. `int`, a `struct` event) from compiling against tracing, metrics, or request logging — even though the core pipeline accepted them. v6 relaxes the constraint to `TRequest : notnull` (and adds `TResponse : notnull`), matching the core. No call site changes; pipelines that were already reference-type requests are unaffected, and value-type-request pipelines can now attach the diagnostics and logging middleware.

```csharp
// v6 — a value-type request pipeline can now be instrumented
using var handler = RequestHandlerBuilder.Create<int, int>()
    .Build()
    .UseRequestDiagnostics()
    .UseSerilogRequestLogging();
```

### Update the package version

```bash
dotnet add package MSL.Plumber.Pipeline
```

## v4.x to v5.x

v5 makes no breaking changes. Code that compiles against v4 compiles against v5 without modification. The public API of `MSL.Plumber.Pipeline` is unchanged, and the target framework remains .NET 10. To upgrade, update the package version:

```bash
dotnet add package MSL.Plumber.Pipeline
```

v5 adds two optional packages. Install either one only if your application needs it.

### Serilog request logging

`MSL.Plumber.Serilog.Extensions` adds per-request Serilog request logging as middleware. It is optional and does not change the core pipeline. See [Serilog Extensions](Serilog-Extensions).

### OpenTelemetry tracing and metrics

`MSL.Plumber.Diagnostics` adds two middleware that instrument each request: a tracing span and a set of metrics. They record to the in-box `System.Diagnostics.ActivitySource` and `Meter`, so the package carries no OpenTelemetry SDK dependency. See [Diagnostics](Diagnostics).

## v3.x to v4.x

v4 changes three behaviors; most code compiles unchanged.

### `AddDefaultConfigurationSources` defaults to `Production`

v3 loaded `appsettings.Development.json` when `DOTNET_ENVIRONMENT` was unset. v4 defaults to `Production`, matching the .NET host convention — an unconfigured machine gets the locked-down configuration, and developers opt in to dev settings.

Set the variable on machines that should keep loading Development config:

```bash
export DOTNET_ENVIRONMENT=Development
```

Only `AddDefaultConfigurationSources()` reads the variable — explicit `AddJsonFile` calls load whatever file you name. See [Building a pipeline](Building-A-Pipeline#adddefaultconfigurationsources) for the full source list.

### Disposal is async-aware

`RequestHandler<TRequest, TResponse>` and `PlumberApplicationFactory<TRequest, TResponse>` implement `IAsyncDisposable` alongside `IDisposable`, and the per-request DI scope is disposed asynchronously. Services that implement only `IAsyncDisposable` now dispose correctly; in v3 they threw `InvalidOperationException` at scope or provider teardown.

```csharp
// v3
using var handler = builder.Build();
```

```csharp
// v4 — prefer await using in async contexts
await using var handler = builder.Build();
```

`using` remains valid when every registered disposable implements `IDisposable`. Host-mode handlers built via `RequestHandler.Create(IServiceProvider)` keep their ownership contract — `Dispose` and `DisposeAsync` both leave the externally-owned provider untouched.

### `reloadOnChange` support removed

Plumber no longer watches configuration files. The `reloadOnChange` parameter is gone from `AddJsonFile` (the three-arg overload), `AddUserSecrets`, and `AddDefaultConfigurationSources`. In-place file-watching reloaded `IConfiguration` but left the pipeline, provider, and bound options built-once — a split-brain — and it doesn't fit how host-free workloads deploy.

```csharp
// v3
.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
```

```csharp
// v4 — drop the argument
.AddJsonFile("appsettings.json", optional: true)
```

To pick up changed config in a long-running process, rebuild and swap the handler — a fresh `Build()` re-reads config. See the [Configuration reload recipe](Recipe-Configuration-Reload) and [Building a pipeline → Reloading configuration](Building-A-Pipeline#reloading-configuration).

## v2.x to v3.x

v3 reshapes the public API around concrete types and explicit configuration, modernizes the dispatch path (expression-tree compiled), and makes timeout exceptions distinguishable from caller cancellation.

The migrations below cover the common cases.

### Interfaces removed

`IRequestHandlerBuilder<TRequest, TResponse>` and `IRequestHandler<TRequest, TResponse>` are gone. Type your variables and parameters with the concrete classes instead.

```csharp
// v2
IRequestHandlerBuilder<MyReq, MyRes> builder = RequestHandlerBuilder.Create<MyReq, MyRes>();
IRequestHandler<MyReq, MyRes> handler = builder.Build();
```

```csharp
// v3
RequestHandlerBuilder<MyReq, MyRes> builder = RequestHandlerBuilder.Create<MyReq, MyRes>();
RequestHandler<MyReq, MyRes> handler = builder.Build();
```

### `Void` to `Unit`

The no-response type was renamed.

```csharp
// v2
RequestHandlerBuilder.Create<SqsEvent, Void>();
```

```csharp
// v3
RequestHandlerBuilder.Create<SqsEvent, Unit>();
```

`Unit` is a `readonly record struct` borrowed from F# and Haskell. It lets pipelines with no meaningful response stay typed uniformly as `RequestHandler<TRequest, TResponse>`.

### Configuration is no longer auto-loaded

v3 makes configuration opt-in. The only thing appended automatically is `args` (via `AddCommandLine`, last so it always wins).

```csharp
// v2 — implicit
var builder = RequestHandlerBuilder.Create<TReq, TRes>(args);
```

```csharp
// v3 — explicit; pick sources individually
var builder = RequestHandlerBuilder.Create<TReq, TRes>(args)
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables();

// or opt back into the conventional set
var builder = RequestHandlerBuilder.Create<TReq, TRes>(args)
    .AddDefaultConfigurationSources();
```

v2 implicitly added `appsettings.json`, environment variables, and user secrets. `AddDefaultConfigurationSources()` excludes user secrets — call `AddUserSecrets<T>()` explicitly with a type from your assembly when you want them.

### `Services` and `Configuration` properties to callbacks

The builder no longer exposes mutable `Services` and `Configuration` properties. Use the `Configure*` callbacks; they run at `Build()` time, with the built `IConfiguration` available where appropriate.

```csharp
// v2
var builder = RequestHandlerBuilder.Create<TReq, TRes>();
builder.Services.AddSingleton<IMyService, MyService>();
builder.Configuration.AddInMemoryCollection(...);
```

```csharp
// v3
var builder = RequestHandlerBuilder.Create<TReq, TRes>()
    .AddInMemoryCollection(...)
    .ConfigureServices((services, configuration) =>
    {
        services.AddSingleton<IMyService, MyService>();
    });
```

### Use method injection on `InvokeAsync` for scoped or transient services

Middleware constructor parameters are now resolved from the **root** provider, and the middleware itself is constructed **once** at registration time.

For scoped or transient services (such as `DbContext` or `HttpClient`), use method injection on `InvokeAsync` — those parameters are resolved from the per-request scope on every invocation.

```csharp
// v2 — DbContext was captured in the singleton middleware
internal sealed class SaveMiddleware(
    RequestMiddleware<TReq, TRes> next,
    AppDbContext db)
{
    public async Task InvokeAsync(RequestContext<TReq, TRes> context)
    {
        await db.SaveAsync(context.Request);
        await next(context);
    }
}
```

```csharp
// v3 — DbContext is resolved fresh from the per-request scope
internal sealed class SaveMiddleware(RequestMiddleware<TReq, TRes> next)
{
    public async Task InvokeAsync(
        RequestContext<TReq, TRes> context,
        AppDbContext db)
    {
        await db.SaveAsync(context.Request);
        await next(context);
    }
}
```

Constructor injection remains the right choice for genuinely-singleton dependencies — `ILogger<T>`, `TimeProvider`, an options instance bound from configuration. The class is constructed once at registration time and reused; the captured dependency is shared across all requests, which matches the singleton lifetime. See [Middleware](Middleware) for the full lifetime story.

### Timeout exceptions are distinguishable

v3 throws `TimeoutException` for handler timeouts and `OperationCanceledException` for caller cancellation. If both fire, caller cancellation wins.

Update any catch clauses that distinguished them by message.

```csharp
// v2
catch (OperationCanceledException ex)
{
    if (ex.Message.Contains("timeout")) { /* ... */ }
}
```

```csharp
// v3
catch (TimeoutException) { /* handler timeout */ }
catch (OperationCanceledException) { /* caller cancellation */ }
```

v2 surfaced both cases as `OperationCanceledException`, so callers had to inspect the message to tell them apart.

### Handler is `IDisposable`

Wrap the handler in `using`. The handler owns the service provider it built — leaking it leaks the provider, the `IConfiguration` root, and any `IDisposable` services.

```csharp
// v2
var handler = builder.Build();
var response = await handler.InvokeAsync(request);
```

```csharp
// v3
using var handler = builder.Build();
var response = await handler.InvokeAsync(request);
```

The exception is host-mode handlers built via `RequestHandler.Create(IServiceProvider)` — those reuse an externally-owned provider and leave it untouched on `Dispose`. The wrapping `using` only marks the handler itself disposed.

## See also

- [Concepts](Concepts)
- [Building a pipeline](Building-A-Pipeline)
- [Middleware](Middleware)
