# API Cheat Sheet

A quick reference of every public type and member in `Plumber` and `Plumber.Testing`. Each entry shows the signature and a one-line description; for the narrative explanation, follow the links to the topic pages.

## RequestHandlerBuilder

`public static class RequestHandlerBuilder` — static factory for the generic builder.

| Member | Description |
|---|---|
| `static RequestHandlerBuilder<TRequest, TResponse> Create<TRequest, TResponse>() where TRequest : notnull` | Creates an empty builder. No configuration sources, no command-line args. |
| `static RequestHandlerBuilder<TRequest, TResponse> Create<TRequest, TResponse>(string[] args) where TRequest : notnull` | Same, but appends `args` via `AddCommandLine` last during `Build()` so command-line values win. |

See [Building a pipeline](Building-A-Pipeline) for usage.

Source: [RequestHandlerBuilder.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestHandlerBuilder.cs)

## RequestHandlerBuilder&lt;TRequest, TResponse&gt;

`public sealed class RequestHandlerBuilder<TRequest, TResponse> where TRequest : notnull` — collects configuration, services, and logging callbacks, then produces a `RequestHandler` on `Build()`. Construction is internal; obtain instances via `RequestHandlerBuilder.Create`.

| Member | Description |
|---|---|
| `RequestHandlerBuilder<TRequest, TResponse> ConfigureConfiguration(Action<IConfigurationBuilder, string[]> configure)` | Queues a callback that runs against the per-build `IConfigurationBuilder` during `Build()`, before `AddCommandLine` is appended. |
| `RequestHandlerBuilder<TRequest, TResponse> ConfigureServices(Action<IServiceCollection, IConfiguration> configure)` | Queues a service-registration callback. Receives the built `IConfiguration` for binding options. |
| `RequestHandlerBuilder<TRequest, TResponse> ConfigureLogging(Action<ILoggingBuilder> configure)` | Queues a logging-setup callback. Logging infrastructure is registered only when at least one callback is present. |
| `RequestHandlerBuilder<TRequest, TResponse> AddJsonFile(string path, bool optional)` | Adds a JSON configuration file. |
| `RequestHandlerBuilder<TRequest, TResponse> AddJsonFile(string path, bool optional, bool reloadOnChange)` | Adds a JSON file with reload-on-change support. |
| `RequestHandlerBuilder<TRequest, TResponse> AddInMemoryCollection(IEnumerable<KeyValuePair<string, string?>>? initialData = null)` | Adds an in-memory key/value source. |
| `RequestHandlerBuilder<TRequest, TResponse> AddEnvironmentVariables()` | Adds all environment variables. |
| `RequestHandlerBuilder<TRequest, TResponse> AddEnvironmentVariables(string prefix)` | Adds environment variables with the given prefix; the prefix is stripped. |
| `RequestHandlerBuilder<TRequest, TResponse> SetBasePath(string path)` | Sets the base path used by file-based configuration providers. |
| `RequestHandlerBuilder<TRequest, TResponse> AddUserSecrets(string secretsid, bool optional)` | Adds user secrets identified by an explicit secrets id. |
| `RequestHandlerBuilder<TRequest, TResponse> AddUserSecrets<T>() where T : class` | Adds user secrets discovered via the `UserSecretsIdAttribute` on `T`'s assembly. |
| `RequestHandlerBuilder<TRequest, TResponse> AddUserSecrets<T>(bool optional) where T : class` | Same, with optionality. |
| `RequestHandlerBuilder<TRequest, TResponse> AddUserSecrets<T>(bool optional, bool reloadOnChange) where T : class` | Same, with reload-on-change. |
| `RequestHandlerBuilder<TRequest, TResponse> AddDefaultConfigurationSources()` | Adds `appsettings.json`, `appsettings.{ENV}.json`, `DOTNET_*` env vars, and all env vars. User secrets are excluded — call `AddUserSecrets<T>()` separately. |
| `RequestHandler<TRequest, TResponse> Build()` | Builds a handler with `Timeout.InfiniteTimeSpan`. Each call produces an independent handler with its own service provider. |
| `RequestHandler<TRequest, TResponse> Build(TimeSpan timeout)` | Builds a handler with the specified per-request timeout. |

The builder does not implement `ILoggingBuilder` or `IMetricsBuilder` and does not expose `Services` or `Configuration` properties — every customization flows through the `Configure*` callbacks above.

See [Building a pipeline](Building-A-Pipeline) for usage.

Source: [RequestHandlerBuilder{TRequest, TResponse}.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestHandlerBuilder%7BTRequest,%20TResponse%7D.cs)

## RequestHandler

`public static class RequestHandler` — static factory for handlers backed by an externally-owned `IServiceProvider`. For the standalone case, use `RequestHandlerBuilder.Create`.

| Member | Description |
|---|---|
| `static RequestHandler<TRequest, TResponse> Create<TRequest, TResponse>(IServiceProvider services) where TRequest : notnull` | Creates a handler that reuses an existing provider. No timeout. The handler does not take ownership. |
| `static RequestHandler<TRequest, TResponse> Create<TRequest, TResponse>(IServiceProvider services, TimeSpan timeout) where TRequest : notnull` | Same, with a per-request timeout. |

The injected provider must support `IServiceScopeFactory`. If a `TimeProvider` is registered in the provider it is used; otherwise `TimeProvider.System` is used. See the host-mode section in [Advanced](Advanced).

Source: [RequestHandler.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestHandler.cs)

## RequestHandler&lt;TRequest, TResponse&gt;

`public sealed class RequestHandler<TRequest, TResponse> : IDisposable where TRequest : notnull` — the compiled pipeline. Construction is internal; obtain instances from `RequestHandlerBuilder<TRequest, TResponse>.Build()` or `RequestHandler.Create`.

| Member | Description |
|---|---|
| `TimeSpan Timeout { get; }` | Per-request timeout. `Timeout.InfiniteTimeSpan` disables it. |
| `Task<TResponse?> InvokeAsync(TRequest request)` | Invokes the pipeline. Builds the pipeline lazily on first call. |
| `Task<TResponse?> InvokeAsync(TRequest request, CancellationToken cancellationToken)` | Invokes with a caller-supplied cancellation token, linked with the internal timeout source when `Timeout` is finite. |
| `RequestHandler<TRequest, TResponse> Use(Func<RequestMiddleware<TRequest, TResponse>, RequestMiddleware<TRequest, TResponse>> middleware)` | Registers a middleware factory. |
| `RequestHandler<TRequest, TResponse> Use(Func<RequestContext<TRequest, TResponse>, RequestMiddleware<TRequest, TResponse>, Task> middleware)` | Registers an inline `(context, next)` delegate. |
| `RequestHandler<TRequest, TResponse> Use<TMiddleware>() where TMiddleware : class` | Registers a class middleware. The class is constructed once at registration via `ActivatorUtilities`; dispatch is expression-tree-compiled. |
| `RequestHandler<TRequest, TResponse> Use<TMiddleware>(params object[] parameters) where TMiddleware : class` | Same, with extra constructor arguments inserted after `next` and before DI-resolved parameters. |
| `void Dispose()` | Disposes the owned service provider when the handler was built via `RequestHandlerBuilder`. Externally-owned providers (host mode) are left alone. |

Calling `Use` after the first `InvokeAsync` throws `InvalidOperationException` — the pipeline is built lazily on first invoke and frozen thereafter. `InvokeAsync` after `Dispose` throws `ObjectDisposedException`.

Cancellation behaviour: a handler timeout surfaces as `TimeoutException`; caller cancellation surfaces as `OperationCanceledException`; if both fire, caller cancellation wins.

See [Building a pipeline](Building-A-Pipeline), [Middleware](Middleware), and [Request lifecycle](Request-Lifecycle).

Source: [RequestHandler{TRequest, TResponse}.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestHandler%7BTRequest,%20TResponse%7D.cs)

## RequestContext&lt;TRequest, TResponse&gt;

`public sealed class RequestContext<TRequest, TResponse> where TRequest : notnull` — the per-invocation context that flows through every middleware. Construction is internal.

| Member | Description |
|---|---|
| `TRequest Request { get; }` | The request value supplied to `InvokeAsync`. |
| `TResponse? Response { get; set; }` | The response slot. Middleware writes to it on the way in or out. |
| `Ulid Id { get; }` | A `Ulid` for tracing the request across logs and middleware. |
| `DateTime Timestamp { get; }` | Wall-clock time when the context was created (UTC). |
| `TimeSpan Elapsed { get; }` | Monotonic time since the context was created, measured against the registered `TimeProvider`. |
| `IServiceProvider Services { get; }` | The per-request scoped provider; disposed when the pipeline returns. |
| `CancellationToken CancellationToken { get; }` | Cancellation signal for the request. |
| `bool IsCanceled { get; }` | Shorthand for `CancellationToken.IsCancellationRequested`. Lets middleware short-circuit without throwing. |
| `void ThrowIfCanceled()` | Shorthand for `CancellationToken.ThrowIfCancellationRequested()`. |
| `IDictionary<string, object?> Data { get; }` | Lazily-allocated bag for sharing values between middleware. |
| `bool TryGetValue<T>(string key, [NotNullWhen(true)] out T? item)` | Returns `true` only when the key exists and the stored value is a non-null `T`. Zero/default value-type values still return `true`. |

See [Request lifecycle](Request-Lifecycle).

Source: [RequestContext{TRequest, TResponse}.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestContext%7BTRequest,%20TResponse%7D.cs)

## RequestMiddleware&lt;TRequest, TResponse&gt;

`public delegate Task RequestMiddleware<TRequest, TResponse>(RequestContext<TRequest, TResponse> context) where TRequest : notnull`

The unit of work in the pipeline. Class middleware constructors take a `RequestMiddleware<TRequest, TResponse> next` as their first parameter; calling it forwards the context to the next stage.

See [Middleware](Middleware).

Source: [RequestMiddleware{TRequest, TResponse}.cs](https://github.com/marklauter/plumber/blob/main/Plumber/RequestMiddleware%7BTRequest,%20TResponse%7D.cs)

## Unit

`public readonly record struct Unit` — a type with exactly one value, carrying no information. Use as `TResponse` for pipelines with no meaningful return value: event handlers, queue consumers, notification dispatchers.

```csharp
RequestHandlerBuilder.Create<SQSEvent, Unit>();
```

Source: [Unit.cs](https://github.com/marklauter/plumber/blob/main/Plumber/Unit.cs)

## PlumberApplicationFactory&lt;TRequest, TResponse&gt;

`public sealed class PlumberApplicationFactory<TRequest, TResponse> : IDisposable where TRequest : notnull` — testing factory modelled on ASP.NET Core's `WebApplicationFactory<TEntryPoint>`. Wraps the application's real `CreateBuilder` and `Configure` functions, lets tests override services and configuration before `Build()`, and disposes the handler when the factory is disposed.

| Member | Description |
|---|---|
| `PlumberApplicationFactory(Func<string[], RequestHandlerBuilder<TRequest, TResponse>> createBuilder, Func<RequestHandler<TRequest, TResponse>, RequestHandler<TRequest, TResponse>> configurePipeline, string[]? args = null)` | Constructs the factory. `createBuilder` returns the un-built builder; `configurePipeline` adds middleware to a built handler. |
| `PlumberApplicationFactory<TRequest, TResponse> WithBuilder(Action<RequestHandlerBuilder<TRequest, TResponse>> configure)` | Escape hatch — full access to the builder. WAF analog: `WithWebHostBuilder`. |
| `PlumberApplicationFactory<TRequest, TResponse> WithServices(Action<IServiceCollection> configure)` | Sugar for `WithBuilder(b => b.ConfigureServices(...))`. WAF analog: `ConfigureTestServices`. |
| `PlumberApplicationFactory<TRequest, TResponse> WithServices(Action<IServiceCollection, IConfiguration> configure)` | Same, with the built `IConfiguration` available. |
| `PlumberApplicationFactory<TRequest, TResponse> WithLogging(Action<ILoggingBuilder> configure)` | Sugar for `WithBuilder(b => b.ConfigureLogging(...))`. |
| `PlumberApplicationFactory<TRequest, TResponse> WithConfiguration(Action<IConfigurationBuilder> configure)` | Sugar for `WithBuilder(b => b.ConfigureConfiguration(...))`. |
| `PlumberApplicationFactory<TRequest, TResponse> WithInMemorySettings(IEnumerable<KeyValuePair<string, string?>> settings)` | Adds an in-memory configuration source. Common test-stubbing pattern. |
| `RequestHandler<TRequest, TResponse> CreateHandler()` | Builds the handler on first call; subsequent calls return the cached instance. WAF analog: `CreateClient`. After this is called, `With*` calls throw `InvalidOperationException`. |
| `Task<TResponse?> InvokeAsync(TRequest request, CancellationToken cancellationToken = default)` | Convenience: builds the handler if needed, then invokes the pipeline once. |
| `void Dispose()` | Disposes the cached handler. |

Note: `Plumber.Testing` is a preview package — it lives in the source tree but is not yet published to NuGet. Take a project reference to `Plumber.Testing` directly until it ships.

See [PlumberApplicationFactory](PlumberApplicationFactory).

Source: [PlumberApplicationFactory.cs](https://github.com/marklauter/plumber/blob/main/Plumber.Testing/PlumberApplicationFactory.cs)

## See also

- [Building a pipeline](Building-A-Pipeline)
- [Middleware](Middleware)
- [Request lifecycle](Request-Lifecycle)
- [PlumberApplicationFactory](PlumberApplicationFactory)
