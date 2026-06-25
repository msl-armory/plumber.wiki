# Webhook Receiver

A minimal API endpoint that receives a webhook (Stripe, GitHub, Slack, Shopify, or your own internal one), validates the signature, parses the payload, dispatches to a workflow, and acknowledges receipt. Each of these steps matters: signature verification has to happen, payloads have to be parsed and validated, and downstream work has to be routed. You want each step to be composable, testable, and visible in one place.

This is a focused variant of [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration). That recipe sets up the host-mode pattern: register the handler as a singleton via `RequestHandler.Create<TReq, TRes>(sp)`, inject it into your endpoint, and each `InvokeAsync` call gets its own DI scope from the host. This page assumes you've seen it and concentrates on webhook-specific concerns: signature verification, raw-body capture, idempotency, and acknowledgement semantics.

## When this recipe applies

You have an inbound webhook endpoint that:

- Verifies an HMAC signature against a shared secret.
- Parses the body into a typed payload (often a discriminated union).
- Dispatches to one of several handlers based on payload type.
- Returns 200 quickly so the provider stops retrying.

Each of those is a separate concern; each becomes one middleware. Plumber threads them together with a shared context, a per-request dependency injection scope, and a typed request/response.

## Project setup

```bash
dotnet new web -n Webhooks.Api
cd Webhooks.Api
dotnet add package MSL.Plumber.Pipeline
```

## The request type

The pipeline needs three things on the request:

- The raw body bytes — signature verification runs over the raw bytes, not the parsed JSON.
- The headers — the signature lives in one of them.
- A slot for the parsed payload — filled in by middleware.

A record makes that explicit:

```csharp
public sealed record WebhookRequest(
    string Provider,
    ReadOnlyMemory<byte> Body,
    IReadOnlyDictionary<string, string> Headers);
```

The response type carries the HTTP status code and an optional body. The endpoint translates that into an `IResult`:

```csharp
public sealed record WebhookResponse(int StatusCode, object? Body = null)
{
    public static readonly WebhookResponse Ok = new(200);
    public static readonly WebhookResponse Unauthorized = new(401, new { error = "invalid signature" });
    public static readonly WebhookResponse BadRequest = new(400, new { error = "malformed payload" });
}
```

The parsed payload doesn't live on the request type. It's added to `context.Data` by the parsing middleware so the dispatcher can read it without leaking parsing concerns into upstream code.

## The pipeline

Three middleware, in order. Signature first (a 401 short-circuits the rest), then parsing (a 400 short-circuits the dispatcher), then dispatch.

```csharp
internal static class WebhookPipeline
{
    public static RequestHandler<WebhookRequest, WebhookResponse> Configure(
        RequestHandler<WebhookRequest, WebhookResponse> handler) =>
        handler
            .Use<SignatureMiddleware>()
            .Use<ParsePayloadMiddleware>()
            .Use<DispatchMiddleware>();
}

internal static class WebhookDataKeys
{
    public const string Payload = "webhook.payload";
}
```

### SignatureMiddleware

Reads the secret from configuration (per provider), computes the HMAC, compares it constant-time to the header value, and short-circuits with `WebhookResponse.Unauthorized` on mismatch.

```csharp
internal sealed class SignatureMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next,
    ILogger<SignatureMiddleware> logger,
    IOptionsMonitor<WebhookSecrets> secrets)
{
    public Task InvokeAsync(RequestContext<WebhookRequest, WebhookResponse> context)
    {
        var provider = context.Request.Provider;
        var secret = secrets.CurrentValue.GetSecret(provider);
        if (secret is null)
        {
            logger.LogWarning("no secret configured for provider {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        if (!context.Request.Headers.TryGetValue("X-Signature", out var sent))
        {
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        var expected = ComputeHmac(secret, context.Request.Body.Span);

        // Convert.FromHexString throws FormatException on a non-hex or
        // odd-length header. The header is attacker-controlled, so a malformed
        // value must be treated as an authentication failure (401), not allowed
        // to bubble up as an unhandled 500.
        byte[] actual;
        try
        {
            actual = Convert.FromHexString(sent);
        }
        catch (FormatException)
        {
            logger.LogWarning("malformed signature header for {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            logger.LogWarning("signature mismatch for {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        return next(context);
    }

    private static byte[] ComputeHmac(string secret, ReadOnlySpan<byte> body)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        return HMACSHA256.HashData(key, body);
    }
}
```

`WebhookSecrets` holds a per-provider secret map and exposes the `GetSecret(provider)` lookup the middleware calls:

```csharp
public sealed class WebhookSecrets
{
    public Dictionary<string, string> Providers { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public string? GetSecret(string provider) =>
        Providers.TryGetValue(provider, out var secret) ? secret : null;
}
```

`IOptionsMonitor<WebhookSecrets>` is a singleton; constructor injection is fine. `FixedTimeEquals` keeps the comparison constant-time so a timing attack can't recover bytes of the signature.

The header name varies by provider (`Stripe-Signature`, `X-Hub-Signature-256`, `X-Slack-Signature`). For multi-provider receivers, switch on `context.Request.Provider` and select the right header name; the verification logic is otherwise the same.

### ParsePayloadMiddleware

Parses the JSON body into a typed payload and stashes it in `context.Data`. A failed parse short-circuits with `WebhookResponse.BadRequest`.

```csharp
internal sealed class ParsePayloadMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next,
    ILogger<ParsePayloadMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<WebhookRequest, WebhookResponse> context)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<WebhookPayload>(
                context.Request.Body.Span,
                JsonOptions.Default);

            if (payload is null)
            {
                context.Response = WebhookResponse.BadRequest;
                return Task.CompletedTask;
            }

            context.Data[WebhookDataKeys.Payload] = payload;
            return next(context);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "malformed webhook body");
            context.Response = WebhookResponse.BadRequest;
            return Task.CompletedTask;
        }
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OrderCreatedPayload), "order.created")]
[JsonDerivedType(typeof(OrderRefundedPayload), "order.refunded")]
public abstract record WebhookPayload(string Type);

public sealed record OrderCreatedPayload(string OrderId, decimal Total) : WebhookPayload("order.created");
public sealed record OrderRefundedPayload(string OrderId, decimal Amount) : WebhookPayload("order.refunded");
```

`WebhookPayload` is abstract, so `System.Text.Json` cannot construct it without polymorphism configured — deserializing the base type directly would throw at runtime. The `[JsonPolymorphic]` and `[JsonDerivedType]` attributes tell the serializer to read the `"type"` discriminator field and pick the matching derived record.

The deserialization uses `JsonOptions.Default`, a small static holder that exposes a `JsonSerializerOptions` built with the web defaults:

```csharp
public static class JsonOptions
{
    public static readonly JsonSerializerOptions Default =
        new(JsonSerializerDefaults.Web);
}
```

`JsonSerializerDefaults.Web` sets `PropertyNameCaseInsensitive = true`, so the providers' camelCase JSON (`{"orderId":"…","total":42.0}`) binds onto the PascalCase record properties (`OrderId`, `Total`). Without it, those properties would silently come back as their defaults.

`JsonSerializer.Deserialize` operating on `ReadOnlySpan<byte>` skips a UTF-8-to-string conversion. For high-throughput webhook endpoints, that's a meaningful performance improvement.

### DispatchMiddleware

Reads the payload from `context.Data`, routes to the right handler, sets `WebhookResponse.Ok` on success.

```csharp
internal sealed class DispatchMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next)
{
    public async Task InvokeAsync(
        RequestContext<WebhookRequest, WebhookResponse> context,
        IOrderService orders)
    {
        if (!context.TryGetValue<WebhookPayload>(WebhookDataKeys.Payload, out var payload))
        {
            context.Response = WebhookResponse.BadRequest;
            return;
        }

        switch (payload)
        {
            case OrderCreatedPayload created:
                await orders.HandleCreatedAsync(created, context.CancellationToken);
                break;
            case OrderRefundedPayload refunded:
                await orders.HandleRefundedAsync(refunded, context.CancellationToken);
                break;
            default:
                // unknown payload — ack so the provider stops retrying.
                break;
        }

        context.Response = WebhookResponse.Ok;
        await next(context);
    }
}
```

The dispatcher depends on a small `IOrderService` abstraction — the interface declares the two handlers it calls, and a minimal implementation does the downstream work (here, just logging):

```csharp
public interface IOrderService
{
    Task HandleCreatedAsync(OrderCreatedPayload payload, CancellationToken cancellationToken);
    Task HandleRefundedAsync(OrderRefundedPayload payload, CancellationToken cancellationToken);
}

public sealed class OrderService(ILogger<OrderService> logger) : IOrderService
{
    public Task HandleCreatedAsync(OrderCreatedPayload payload, CancellationToken cancellationToken)
    {
        logger.LogInformation("order created: {OrderId} total={Total}", payload.OrderId, payload.Total);
        return Task.CompletedTask;
    }

    public Task HandleRefundedAsync(OrderRefundedPayload payload, CancellationToken cancellationToken)
    {
        logger.LogInformation("order refunded: {OrderId} amount={Amount}", payload.OrderId, payload.Amount);
        return Task.CompletedTask;
    }
}
```

`IOrderService` is scoped, so it goes on `InvokeAsync` (method injection) rather than in the constructor. A new instance is resolved from the per-request scope on every webhook call.

## The endpoint

The endpoint reads the raw body, builds the request record, invokes the handler, and converts the response into an `IResult`:

```csharp
var builder = WebApplication.CreateBuilder(args);

// The configuration is flat: `Webhooks:<provider> = <secret>`. The binder
// can't project that onto the `Providers` dictionary without a wrapping
// section, so bind it by hand — walk the `Webhooks` children and copy each
// provider/secret pair into the options instance.
builder.Services.Configure<WebhookSecrets>(opts =>
{
    foreach (var child in builder.Configuration.GetSection("Webhooks").GetChildren())
    {
        if (child.Value is { } value)
        {
            opts.Providers[child.Key] = value;
        }
    }
});

builder.Services.AddScoped<IOrderService, OrderService>();

builder.Services.AddSingleton(sp =>
    WebhookPipeline.Configure(
        RequestHandler.Create<WebhookRequest, WebhookResponse>(sp)));

var app = builder.Build();

app.MapPost("/webhook/{provider}", async (
    string provider,
    HttpRequest http,
    RequestHandler<WebhookRequest, WebhookResponse> handler,
    CancellationToken cancellationToken) =>
{
    using var ms = new MemoryStream();
    await http.Body.CopyToAsync(ms, cancellationToken);

    var headers = http.Headers
        .ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    var request = new WebhookRequest(provider, ms.ToArray(), headers);
    var response = await handler.InvokeAsync(request, cancellationToken);

    return response is null
        ? Results.Problem("pipeline returned no response", statusCode: 500)
        : Results.Json(response.Body, statusCode: response.StatusCode);
});

app.Run();
```

A few details are worth noting.

The body is read into memory before signature verification. Webhook bodies are small (rarely more than a few KB) and signature verification needs the bytes. For the rare endpoint that receives large payloads, switch to `RecyclableMemoryStreamManager` or stream straight into a hash function and re-read for parsing.

The `provider` route token tells the signature and parsing middleware which secret to use and which payload schema to expect. Having one endpoint per provider works equally well — the pipeline shape doesn't change.

## Idempotency

Webhook providers retry. The same message ID arrives multiple times, sometimes seconds apart and sometimes hours apart. The receiver decides how to handle it.

### Tracking message IDs

The simplest reliable approach: track the message ID (most providers include one in a header) and short-circuit duplicates with 200 OK. A middleware between signature and parse:

```csharp
internal sealed class IdempotencyMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next)
{
    public async Task InvokeAsync(
        RequestContext<WebhookRequest, WebhookResponse> context,
        IIdempotencyStore store)
    {
        if (!context.Request.Headers.TryGetValue("X-Message-Id", out var id))
        {
            await next(context);
            return;
        }

        if (await store.SeenAsync(id, context.CancellationToken))
        {
            context.Response = WebhookResponse.Ok; // already processed; ack again.
            return;
        }

        await next(context);

        if (context.Response?.StatusCode == 200)
        {
            await store.RecordAsync(id, context.CancellationToken);
        }
    }
}
```

The store can be Redis, a database table with a unique index, or whatever fits your latency budget. Record the ID *after* a successful processing so a transient failure on the first attempt lets the retry come through.

### Exactly-once boundaries

For exactly-once semantics across processing and storage, the receiver alone is not enough — you need transactional outbox or two-phase commit downstream. The webhook layer's job is to tell the provider that it received the message and to prevent the same effect from being applied twice.

## Ack semantics

Webhook providers retry on non-2xx responses. The status codes the pipeline returns matter:

| Status | When to use |
|---|---|
| 200 OK | Pipeline ran successfully (or processed successfully on a previous attempt). |
| 400 Bad Request | The body is malformed. The provider will keep retrying — log loudly. |
| 401 Unauthorized | Signature missing or mismatched. Often a misconfigured secret on either end. |
| 500 Internal Server Error | Unhandled exception. The provider will retry; you get a window to fix the underlying issue. |

The pipeline above maps these explicitly. The endpoint translates whatever the pipeline returns into the corresponding HTTP response.

### Catching unhandled exceptions

For unhandled exceptions, the endpoint catches at the `Results.Problem` line — `InvokeAsync` returning null, plus an outer try/catch if you want to log the exception before letting ASP.NET Core convert it to 500:

```csharp
try
{
    var response = await handler.InvokeAsync(request, cancellationToken);
    return response is null
        ? Results.Problem("pipeline returned no response", statusCode: 500)
        : Results.Json(response.Body, statusCode: response.StatusCode);
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "webhook pipeline failed for {Provider}", provider);
    return Results.Problem(statusCode: 500);
}
```

For structured logging across the pipeline, layer an [error boundary middleware](https://github.com/marklauter/plumber#error-handling) above signature verification — a top-of-chain middleware that catches everything below it and logs with the request ID before rethrowing.

## Testing

There are two test surfaces: the pipeline directly (fast and deterministic), and the endpoint through `WebApplicationFactory<Program>` (end-to-end, including the body capture and routing).

```csharp
public sealed class WebhookPipelineTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> factory;

    public WebhookPipelineTests(WebApplicationFactory<Program> factory) =>
        this.factory = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection([
                new("Webhooks:stripe", "test-secret"),
            ])));

    [Fact]
    public async Task ValidSignatureProducesOkAsync()
    {
        var body = """{"type":"order.created","orderId":"ord-1","total":42.0}"""u8.ToArray();
        var signature = ComputeHexHmac("test-secret", body);

        using var client = factory.CreateClient();
        using var content = new ByteArrayContent(body);
        content.Headers.Add("X-Signature", signature);

        var response = await client.PostAsync("/webhook/stripe", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task BadSignatureProducesUnauthorizedAsync()
    {
        var body = """{"type":"order.created","orderId":"ord-1","total":42.0}"""u8.ToArray();

        using var client = factory.CreateClient();
        using var content = new ByteArrayContent(body);
        content.Headers.Add("X-Signature", "deadbeef");

        var response = await client.PostAsync("/webhook/stripe", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string ComputeHexHmac(string secret, byte[] body) =>
        Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
}
```

A fixed signing secret in test configuration keeps the signature math deterministic. For more on `WebApplicationFactory` patterns, see [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration#testing). For pipeline-only testing patterns, see [Testing](Testing).

## Tested against

- .NET 10
- ASP.NET Core 10
- `MSL.Plumber.Pipeline` 5.*
- `Microsoft.AspNetCore.Mvc.Testing` 10.0.0

## See also

- [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration) — parent recipe with full host-mode DI details
- [Recipe-Aws-Lambda-Api-Gateway](Recipe-Aws-Lambda-Api-Gateway) — the Lambda webhook variant for serverless deployments
- [Middleware](Middleware) — middleware reference
- [Request-Lifecycle](Request-Lifecycle) — short-circuiting, `context.Data`, error handling
- [Testing](Testing) — testing strategy overview
- [Home](Home)
