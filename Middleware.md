# Middleware

A middleware is a unit of work in the pipeline. It receives the [`RequestContext<TRequest, TResponse>`](Request-Lifecycle) — the per-call package carrying the request, response slot, scoped services, and cancellation token — does something with it, and either calls `next(context)` to continue the chain or returns without calling `next` to short-circuit the rest of the pipeline.

The execution model — the onion model, the `next` delegate, and the per-request dependency injection (DI) scope — is covered in [Concepts](Concepts).

Middleware comes in two forms:

- A **delegate** registered inline — best for one-off transformations with no dependencies.
- A **class** registered by type — best when you need DI, want to test the middleware in isolation, or expect to share it across pipelines.

## The RequestMiddleware delegate

`RequestMiddleware<TRequest, TResponse>` is the underlying delegate type:

```csharp
public delegate Task RequestMiddleware<TRequest, TResponse>(
    RequestContext<TRequest, TResponse> context)
    where TRequest : notnull;
```

Every middleware in the pipeline — delegate or class — is ultimately compiled down to one of these. The "next" middleware passed to your code is itself a `RequestMiddleware<TRequest, TResponse>`; calling it advances the chain by one step.

The pipeline is built right-to-left at first invocation: each registered component wraps the next-in-line into a single delegate that the handler invokes.

## Delegate middleware

Two `Use` overloads accept delegates:

```csharp
RequestHandler<TReq, TRes> Use(
    Func<RequestMiddleware<TReq, TRes>, RequestMiddleware<TReq, TRes>> middleware);

RequestHandler<TReq, TRes> Use(
    Func<RequestContext<TReq, TRes>, RequestMiddleware<TReq, TRes>, Task> middleware);
```

The second overload is the one you'll use almost always — `(context, next) => ...`:

```csharp
handler.Use(async (context, next) =>
{
    context.ThrowIfCanceled();

    var stopwatch = Stopwatch.StartNew();
    await next(context);
    stopwatch.Stop();

    Console.WriteLine($"{context.Id} took {stopwatch.ElapsedMilliseconds}ms");
});
```

The first overload — `next => context => ...` — exposes the lower-level shape and is occasionally useful when you want to capture state outside the per-call closure or when you're composing middleware programmatically.

Delegate middleware is the right choice for adapters and one-off transformations: a quick header rewrite, a logging line, a stopwatch wrapper around the rest of the pipeline. Use class middleware as soon as the work has dependencies or is worth testing separately.

## Class middleware — convention

Plumber recognizes a middleware class by its shape, not by an attribute or interface:

1. The constructor's **first parameter** must be `RequestMiddleware<TRequest, TResponse> next`.
2. There must be a `public Task InvokeAsync(...)` method whose **first parameter** is `RequestContext<TRequest, TResponse>`.

A minimal example:

```csharp
internal sealed class NormalizeMiddleware(RequestMiddleware<string, TextReport> next)
{
    public Task InvokeAsync(RequestContext<string, TextReport> context)
    {
        context.ThrowIfCanceled();
        context.Data["normalized"] = context.Request.ToLowerInvariant();
        return next(context);
    }
}
```

Register with the type-parameter overload:

```csharp
handler.Use<NormalizeMiddleware>();
```

### How it dispatches

At registration time, Plumber finds the `InvokeAsync` method by reflection, validates its shape, builds the instance via `ActivatorUtilities.CreateInstance` (passing `next` first), and **compiles the dispatch into an expression tree**. The per-invocation reflection cost is paid once, at registration. Subsequent invocations call the compiled lambda directly.

If the shape doesn't match, registration throws `InvalidOperationException` with a message naming the offending class.

## Method injection (recommended)

Extra parameters declared on `InvokeAsync` after the required `RequestContext` parameter are resolved from the **per-request scope** — `context.Services` — on every invocation.

This is the safe place for `DbContext`, `HttpClient`, `IUnitOfWork`, and anything else with a per-request lifetime:

```csharp
internal sealed class TokenizeMiddleware(RequestMiddleware<string, TextReport> next)
{
    public Task InvokeAsync(
        RequestContext<string, TextReport> context,  // first parameter must be the context
        ITokenizer tokenizer)                         // resolved from context.Services per request
    {
        context.ThrowIfCanceled();
        context.Data["tokens"] = tokenizer.Tokenize(context.Request);
        return next(context);
    }
}
```

The compiled dispatch reads `context.Services` and calls `GetRequiredService<T>` for each parameter past the first — fresh resolution every call. Scoped services see their per-request instance; transients are constructed afresh each invocation.

Use method injection on `InvokeAsync` for any service you'd hesitate to capture in a singleton.

## Constructor injection (advanced — singleton lifetime)

Constructor parameters after `next` are resolved from the **root** `IServiceProvider`, not from the per-request scope. Plumber constructs the middleware **once** at registration and reuses that instance for every request — effectively a singleton, regardless of how the dependency itself is registered with the DI container.

This is appropriate when the dependency is genuinely a singleton: `ILogger<T>`, `TimeProvider`, an `IOptions<T>` instance bound from configuration, a thread-safe singleton service.

```csharp
internal sealed class LoggingMiddleware(
    RequestMiddleware<string, TextReport> next,
    ILogger<LoggingMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<string, TextReport> context)
    {
        logger.LogInformation("processing {Id}", context.Id);
        await next(context);
        logger.LogInformation(
            "completed {Id} in {Elapsed}ms",
            context.Id,
            context.Elapsed.TotalMilliseconds);
    }
}
```

**Use method injection on `InvokeAsync` for scoped or transient services.** The constructor-resolved instance is captured once at registration time and shared across all requests. A `DbContext` (scoped), an `HttpClient` resolved through `IHttpClientFactory.CreateClient(...)` (transient), or any other request-scoped dependency captured in the constructor will give every request the *same* instance — leading to stale data, thread-safety violations, or `ObjectDisposedException` from a dependency disposed at the end of an unrelated request.

As a general rule, if you're not sure whether the dependency is registered as a singleton, declare it on `InvokeAsync`. Method injection is always safe; constructor injection is only safe when the dependency is genuinely shared.

## Generic middleware

Middleware classes can be generic. Closed-generic registration is just spelling out the type parameters:

```csharp
handler.Use<ErrorBoundary<MyRequest, MyResponse>>();
```

Generic middleware is suited for cross-cutting infrastructure that isn't tied to a specific `(TRequest, TResponse)` pair — error boundaries, retry wrappers, generic logging, generic metrics. The class declares its own type parameters and Plumber treats the closed-over type the same as any other class.

```csharp
internal sealed class ErrorBoundary<TReq, TRes>(
    RequestMiddleware<TReq, TRes> next,
    ILogger<ErrorBoundary<TReq, TRes>> logger)
    where TReq : notnull
{
    public async Task InvokeAsync(RequestContext<TReq, TRes> context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("request {Id} was cancelled", context.Id);
            throw;
        }
        catch (TimeoutException)
        {
            logger.LogWarning("request {Id} timed out", context.Id);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "request {Id} failed", context.Id);
            throw;
        }
    }
}
```

Open-generic registration (registering `ErrorBoundary<,>` for arbitrary `(TReq, TRes)` pairs) isn't a Plumber concept — each handler is already typed to a single `(TRequest, TResponse)` pair, so you only ever register the closed form for the pair the handler was built with.

## Passing extra constructor arguments at registration

The class-middleware `Use` overload accepts `params object[]` for extra constructor arguments:

```csharp
RequestHandler<TReq, TRes> Use<TMiddleware>(params object[] parameters)
    where TMiddleware : class;
```

Declare the constructor with `next` first, your extra parameters second, then any DI-resolved dependencies last:

```csharp
internal sealed class RetryMiddleware(
    RequestMiddleware<TReq, TRes> next,
    int maxAttempts,
    TimeSpan backoff,
    ILogger<RetryMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<TReq, TRes> context)
    {
        for (var attempt = 1; attempt <= maxAttempts; ++attempt)
        {
            try
            {
                await next(context);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger.LogWarning(ex, "attempt {Attempt} failed; retrying", attempt);
                await Task.Delay(backoff, context.CancellationToken);
            }
        }
    }
}
```

Register with the extra arguments after the type parameter:

```csharp
handler.Use<RetryMiddleware>(3, TimeSpan.FromMilliseconds(200));
```

Internally, Plumber prepends `next` to the parameter array and hands it to `ActivatorUtilities.CreateInstance`. `ActivatorUtilities` matches the supplied arguments by **type** before satisfying the rest from the root provider — so the order of the extra parameters in the constructor must match the order of the values in the `Use<>` call.

The same caveat as plain constructor injection applies: any DI-resolved parameter beyond `next` and your extras comes from the root provider and is captured once. Method injection on `InvokeAsync` is still the right place for scoped or transient services.

## Pipeline ordering and lazy build

`Use` calls register components in order. The first component registered wraps everything else and runs first on the way in (and last on the way out). The order is exactly what you'd expect from reading the registrations top to bottom.

### Lazy composition

The pipeline itself is built **lazily** — composition happens on the first `InvokeAsync` call, not at `Build()` time. That's when the registered components are wrapped together right-to-left into a single delegate, and that's when the order becomes fixed. After that point, calling `Use` throws:

```csharp
// pseudocode — illustrates the failure mode
handler.Use<First>();
handler.Use<Second>();
await handler.InvokeAsync(request);   // pipeline built, order frozen
handler.Use<Late>();                  // throws InvalidOperationException
```

Configure all your middleware before the first invocation. The `Configure` method in the [`CreateBuilder`/`Configure` pattern](Building-A-Pipeline#the-createbuilderconfigure-pattern) — a convention that puts builder setup and `Use` calls in two named methods — gives you a single place to add every `Use` call, called once before the handler processes any requests.

The lazy-build also means that `Use` works on host-mode handlers built via `RequestHandler.Create(serviceProvider)` — see [Advanced](Advanced) for the host-integration entry point. The same ordering rules apply.

### Inspecting registrations

`RequestHandler<TRequest, TResponse>.Middleware` exposes one `MiddlewareDescriptor` per registration, in registration order — index 0 is the outermost middleware, the first to see a request:

```csharp
public sealed record MiddlewareDescriptor(Type? MiddlewareType, string DisplayName);
```

- Class registrations (`Use<T>()`) carry the middleware type in `MiddlewareType`; `DisplayName` is the type name.
- Delegate registrations have a `null` `MiddlewareType`; `DisplayName` is the method name for method groups and `MiddlewareDescriptor.DelegateDisplayName` (`"<delegate>"`) for lambdas.

The descriptors are metadata: the component delegates and the compiled pipeline stay private. The list remains readable after the pipeline order becomes fixed on first `InvokeAsync`. Its main consumer is tests — [Testing](Testing#pipeline-composition) shows the assertion pattern.

## See also

- [Building a pipeline](Building-A-Pipeline) — builder configuration, `Build()`, multiple builds
- [Request lifecycle](Request-Lifecycle) — `RequestContext`, short-circuiting, `Unit`, timeouts, error handling
- [Testing](Testing) — testing middleware in isolation and through `PlumberApplicationFactory<TReq, TRes>`
- [Concepts](Concepts) — the onion model and vocabulary
