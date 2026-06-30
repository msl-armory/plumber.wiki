# ASP.NET Core Host Integration

A typed pipeline that runs inside an existing ASP.NET Core host and reuses the host's dependency injection, configuration, and logging. The endpoint receives a request, hands it to a `RequestHandler<TReq, TRes>` registered as a singleton in `builder.Services`, and the handler runs the request through middleware that resolve services from the host's container.

This is the v3 flagship use case. The work might be a webhook endpoint that validates a signature, parses a payload, dispatches to a workflow, and writes to two stores. It might be a scheduled job that calls several services, or an internal API endpoint with five steps that each need their own logger and their own scope. The host already owns dependency injection, and Plumber reuses it.

## When this recipe applies

Reach for host-mode integration when:

- The work is *not* HTTP request handling (or it's HTTP handling complex enough to warrant its own composable chain).
- You already have an ASP.NET Core host with services registered, a configuration root, and logging set up.
- You want each step in the pipeline to be a small, testable unit with access to the same DI container the rest of your app uses.
- You'd rather have one DI graph than two.

The standalone `RequestHandlerBuilder<TReq, TRes>.Build()` path is the right choice when you have *no* host — a Lambda function, a queue-polling console app, a CLI tool. Inside an ASP.NET Core app, building a second DI container next to the host's is wasted work. Host-mode lets the handler share the host's `IServiceProvider`.

## Why host-mode

The whole app uses one DI graph. `IMyService` is registered exactly once, in `builder.Services`, and any other part of the app that wants it gets the same registration. The handler, the controllers, the middleware, the hosted services — all reading from the same container.

The two paths produce a `RequestHandler<TRequest, TResponse>` with the same surface. The difference is who owns the `IServiceProvider`.

```csharp
// Standalone — Plumber owns its own DI, configuration, logging.
using var handler = RequestHandlerBuilder
    .Create<MyRequest, MyResponse>()
    .ConfigureServices((services, _) => services.AddSingleton<IMyService, MyService>())
    .Build()
    .Use<MyMiddleware>();
```

```csharp
// Host-mode — Plumber reuses the host's IServiceProvider.
var handler = RequestHandler
    .Create<MyRequest, MyResponse>(serviceProvider)
    .Use<MyMiddleware>();
```

In standalone mode the handler is `using`-disposed and the service provider it built dies with it. In host-mode the handler holds a reference to the host's provider but does not own it — `Dispose` on the handler does not touch the provider. The host's lifetime governs the provider; Plumber only uses it.

## Project setup

Start from the standard minimal API template:

```bash
dotnet new web -n Webhook.Api
cd Webhook.Api
dotnet add package MSL.Plumber.Pipeline
```

Plumber targets .NET 10. The ASP.NET Core 10 templates target the same framework, so you don't need to reconcile versions.

## Defining the pipeline

The README's `CreateBuilder` + `Configure` split exists for the standalone case. Host-mode removes that split: the host already built DI, so there's no builder to configure. You define a single `Configure` method that takes the host-mode-created handler and adds middleware:

```csharp
internal static class ProcessingPipeline
{
    public static RequestHandler<ProcessRequest, ProcessResponse> Configure(
        RequestHandler<ProcessRequest, ProcessResponse> handler) =>
        handler
            .Use<ValidationMiddleware>()
            .Use<EnrichmentMiddleware>()
            .Use<DispatchMiddleware>();
}
```

Each of the three middleware classes lives in its own file, has its own dependencies, and is independently testable. The pipeline's shape is defined in one place.

The request and response types are records:

```csharp
public sealed record ProcessRequest(string Tenant, JsonElement Payload);

public sealed record ProcessResponse(string CorrelationId, string Status);
```

Here is an example middleware:

```csharp
internal sealed class ValidationMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next,
    ILogger<ValidationMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<ProcessRequest, ProcessResponse> context)
    {
        if (string.IsNullOrWhiteSpace(context.Request.Tenant))
        {
            logger.LogWarning("rejected request {Id}: tenant required", context.Id);
            context.Response = new ProcessResponse(context.Id.ToString(), "rejected");
            return Task.CompletedTask;
        }

        return next(context);
    }
}
```

`ILogger<T>` is a singleton in the host's DI, so constructor injection is fine. Anything per-request goes on `InvokeAsync` — see [Sharing services](#sharing-services) below.

## Registering the handler in the host's DI

The handler is registered as a singleton. The factory builds the host-mode handler, hands it to your `Configure` method, and returns the configured pipeline. From that point forward, the same handler instance is reused for every request:

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IMyService, MyService>();
builder.Services.AddScoped<AppDbContext>();

// EnrichmentMiddleware injects TimeProvider. The .NET 10 host does not register
// TimeProvider for you, so register it explicitly. Without this line the pipeline
// throws InvalidOperationException when it first activates the middleware.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton(sp =>
    ProcessingPipeline.Configure(
        RequestHandler.Create<ProcessRequest, ProcessResponse>(sp)));

var app = builder.Build();
```

`IMyService`/`MyService` and `AppDbContext` stand in for your own application services. Substitute your real types; the registrations above only illustrate that the handler shares the host's container with the rest of your app. `IMyService` is not consumed by the pipeline in this recipe, so a simple interface and implementation of your own will do. `AppDbContext` is method-injected into `DispatchMiddleware` below, so it needs at least a `SaveChangesAsync(CancellationToken)` member to compile. In a real app this is your Entity Framework Core `DbContext`; if you want to copy the recipe verbatim without EF Core, a minimal stand-in compiles:

```csharp
internal sealed class AppDbContext
{
    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
```

### Why singleton

The handler is reusable. It compiles its middleware dispatch once (expression trees, see [Advanced](Advanced) for the codegen details) and reuses that compiled delegate for every invocation.

Each call to `InvokeAsync` creates its own DI scope from the host's `IServiceScopeFactory`, so per-request services are fresh on every call. The singleton handler holds only registration-time state.

Registering the handler as scoped or transient wastes that work. You'd rebuild the same compiled pipeline on every HTTP request and pay the registration cost over and over.

### Cleaning up Program.cs

A small ergonomic improvement: wrap the registration in an extension method.

```csharp
internal static class PipelineRegistration
{
    public static IServiceCollection AddProcessingPipeline(this IServiceCollection services) =>
        services.AddSingleton(sp =>
            ProcessingPipeline.Configure(
                RequestHandler.Create<ProcessRequest, ProcessResponse>(sp)));
}
```

```csharp
builder.Services.AddProcessingPipeline();
```

## Calling from a minimal API endpoint

The handler shows up like any other DI service. Inject it into the endpoint delegate:

```csharp
app.MapPost("/process", async (
    ProcessRequest request,
    RequestHandler<ProcessRequest, ProcessResponse> handler,
    CancellationToken cancellationToken) =>
{
    var response = await handler.InvokeAsync(request, cancellationToken);
    return response is null
        ? Results.Problem("pipeline returned no response", statusCode: 500)
        : Results.Ok(response);
});

app.Run();
```

Two things worth pointing out.

The `CancellationToken` parameter is the one ASP.NET Core gives you — the request-aborted token. Pass it to `InvokeAsync` and Plumber passes it through every middleware. When the client disconnects, the pipeline cancels.

`InvokeAsync` returns `Task<TResponse>` — non-nullable, since `TResponse` is constrained `notnull`. The dispatcher in a webhook-style pipeline is expected to assign `context.Response` on every path. If a reference-type pipeline returns without setting it, the response is `default` (null for a reference type); guard the dispatch path so an unset response can't masquerade as a real one.

For controllers, the shape is the same:

```csharp
[ApiController]
[Route("[controller]")]
public sealed class ProcessController(
    RequestHandler<ProcessRequest, ProcessResponse> handler)
    : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(
        ProcessRequest request,
        CancellationToken cancellationToken)
    {
        var response = await handler.InvokeAsync(request, cancellationToken);
        return response is null ? Problem("pipeline returned no response") : Ok(response);
    }
}
```

## Disposal semantics

The host owns the `IServiceProvider`. Plumber's host-mode handler does not.

In `RequestHandler<TRequest, TResponse>`, the `ownsProvider` flag is `false` for handlers built via `RequestHandler.Create(IServiceProvider)`. `Dispose` (and `DisposeAsync`) flips the `disposed` bit but leaves the provider alone. When the host shuts down, it disposes its own provider, which transitively disposes the singleton handler registration.

Practically:

- In production, the handler is a singleton and the host manages its lifetime. Wrapping it in `using` would dispose it after the first call, and subsequent calls would throw `ObjectDisposedException`. Let the DI container handle its lifetime.
- In tests, you can wrap a host-mode handler in `using` if you want explicit cleanup. The provider it points at is unaffected — only the handler itself is marked disposed.

The standalone path is different. `using var handler = builder.Build()` is mandatory there because Plumber owns the provider and disposing the handler is the only thing that disposes the provider.

The general rule is to match disposal to ownership. If Plumber owns the provider, dispose it. If it doesn't own the provider, leave it alone.

## TimeProvider

`RequestHandler.Create(IServiceProvider)` resolves `TimeProvider` from the provider if one is registered, otherwise falls back to `TimeProvider.System`. Note that the .NET 10 host does not register `TimeProvider` for you, so if any middleware injects `TimeProvider` (as `EnrichmentMiddleware` does), you must register it yourself with `builder.Services.AddSingleton(TimeProvider.System)`. To swap in a fake clock for tests, register `FakeTimeProvider` in the host's `Services` before calling `builder.Build()`:

```csharp
// in a test setup
builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
```

Plumber's `Elapsed` clock and any timeout you configure on the handler will read from that provider. This is the same mechanism the standalone path uses; the only difference is *where* you register the provider.

## Sharing services

Anything in the host's DI is available to Plumber middleware. The two injection styles map to the two service-lifetime categories.

### Constructor injection for singletons

Plumber constructs each middleware once at registration time, so constructor parameters are resolved from the root provider. Things that are safe to capture across all requests live here: `ILogger<T>`, `TimeProvider`, options instances, factories.

```csharp
internal sealed class EnrichmentMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next,
    ILogger<EnrichmentMiddleware> logger,
    TimeProvider clock)
{
    public Task InvokeAsync(RequestContext<ProcessRequest, ProcessResponse> context)
    {
        logger.LogInformation("enriching {Id} at {Now}", context.Id, clock.GetUtcNow());
        return next(context);
    }
}
```

### Method injection for scoped or transient services

The first parameter on `InvokeAsync` is the context. Everything after that is resolved from the per-request scope on every call. This is the safe place for `DbContext`, `HttpClient` (when registered via `IHttpClientFactory`), and anything that should not be shared across requests.

```csharp
internal sealed class DispatchMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next)
{
    public async Task InvokeAsync(
        RequestContext<ProcessRequest, ProcessResponse> context,
        AppDbContext db,
        IHttpClientFactory httpFactory)
    {
        var client = httpFactory.CreateClient("downstream");
        // ... do work ...
        await db.SaveChangesAsync(context.CancellationToken);
        context.Response = new ProcessResponse(context.Id.ToString(), "ok");
    }
}
```

`DispatchMiddleware` is the terminal middleware in the chain. It accepts `next` because Plumber's class-middleware convention requires `RequestMiddleware<TReq, TRes> next` as the first constructor parameter, but it intentionally does not call `next(context)`: it owns the response and ends the pipeline. The last `Use<T>()` in a chain is the natural place to stop short of calling `next`.

The dispatch is compiled to an expression tree once per registration, so per-invocation reflection cost is zero. Method-injected parameters are resolved through `GetRequiredService`, so a missing registration throws fast and clearly at invocation time.

In short, anything you'd inject into a controller, you can inject into a Plumber middleware the same way: use the constructor for singletons and `InvokeAsync` parameters for everything else.

## Sharing data between middleware

Use `RequestContext.Data` for state that flows down the chain. The dictionary is allocated lazily — if your pipeline has nothing to share, it allocates nothing.

```csharp
// In ValidationMiddleware
context.Data["tenant"] = context.Request.Tenant;

// In a downstream middleware
if (context.TryGetValue<string>("tenant", out var tenant))
{
    // ...
}
```

Define your keys as constants on a `DataKeys` class so you can grep for them. The Sample.Cli project is the canonical example.

## Testing

Host-mode pipelines test naturally with `WebApplicationFactory<TEntryPoint>` from `Microsoft.AspNetCore.Mvc.Testing`. The factory builds your real host (with whatever overrides you supply) and you resolve the handler from the host's services.

```csharp
public sealed class ProcessingPipelineTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> factory;

    public ProcessingPipelineTests(WebApplicationFactory<Program> factory) =>
        this.factory = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(services =>
            {
                services.AddSingleton<IMyService, FakeMyService>();
            }));

    [Fact]
    public async Task ValidRequestProducesOkResponseAsync()
    {
        using var scope = factory.Services.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<RequestHandler<ProcessRequest, ProcessResponse>>();

        var response = await handler.InvokeAsync(
            new ProcessRequest("acme", JsonDocument.Parse("{}").RootElement));

        Assert.NotNull(response);
        Assert.Equal("ok", response.Status);
    }

    [Fact]
    public async Task EndpointReturnsOkAsync()
    {
        using var client = factory.CreateClient();
        var content = JsonContent.Create(new { tenant = "acme", payload = new { } });
        var response = await client.PostAsync("/process", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
```

These two test styles complement each other. Resolving the handler directly from `factory.Services` lets you invoke the pipeline without going through Kestrel, which is fast, deterministic, and easy to assert against typed responses. `factory.CreateClient()` wraps the whole stack and is the right approach for testing the endpoint, status codes, and content negotiation.

For more on factory-based testing of standalone pipelines, see [PlumberApplicationFactory](PlumberApplicationFactory) — a test-host equivalent that wraps a standalone builder. For the general testing strategy of direct invocation vs factory, see [Testing](Testing).

## Tested against

- .NET 10
- ASP.NET Core 10
- `MSL.Plumber.Pipeline` 5.*
- `Microsoft.AspNetCore.Mvc.Testing` 10.0.0

## See also

- [Advanced](Advanced) — host-mode internals, custom `TimeProvider`, multiple `Build()` calls
- [Recipe-Background-Service-Worker](Recipe-Background-Service-Worker) — the same host-mode pattern inside a `BackgroundService`
- [Recipe-Webhook-Receiver](Recipe-Webhook-Receiver) — webhook-specific concerns layered on top of this recipe
- [Middleware](Middleware) — full middleware reference: delegate vs class, injection rules
- [Testing](Testing) — strategy overview, when to reach for `WebApplicationFactory` vs `PlumberApplicationFactory`
- [Home](Home)
