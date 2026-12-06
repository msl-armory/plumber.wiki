# Background Service Worker

A long-running worker consumes from a queue (or fires on a timer) and dispatches each unit of work through a Plumber pipeline. The worker runs inside a Generic Host (`Host.CreateApplicationBuilder`), resolves the handler from the host's dependency injection as a singleton, and then invokes it once per item inside `BackgroundService.ExecuteAsync`.

The host-mode DI pattern is the same one [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration) sets up: register the handler as a singleton via `RequestHandler.Create<TReq, TRes>(sp)`, and each `InvokeAsync` call gets its own scope from the host's `IServiceScopeFactory`. This recipe shows the worker shape end-to-end — registration, the consume loop, graceful shutdown, error handling, and how to test the pipeline independently of the worker.

## When this recipe applies

You want a long-running worker that:

- Pulls items off a queue or channel (or wakes on a schedule) and processes them one at a time, or in small batches.
- Runs each unit of work through several composable steps — validation, parsing, dispatching, logging.
- Cancels cleanly when the host shuts down.
- Shares services with the host (config, logger, db context, http client factory).

If the worker exists *outside* of a host — a console app polling SQS until you Ctrl-C it — see [Recipe-Sqs-Polling-Console](Recipe-Sqs-Polling-Console). That's the standalone variant: same shape but Plumber owns its own DI and lifecycle. This recipe assumes the host is doing the lifecycle work for you.

## Project setup

```bash
dotnet new worker -n Queue.Worker
cd Queue.Worker
dotnet add package MSL.Plumber.Pipeline
```

The worker template gives you a `Program.cs` using `Host.CreateApplicationBuilder` and a `Worker.cs` with a `BackgroundService`. You'll replace the worker and add a pipeline alongside it.

## The request type

Pick a request type that represents one unit of work. For a queue worker that's typically the deserialized message:

```csharp
public sealed record QueueMessage(
    string Id,
    string Type,
    JsonElement Payload,
    int DeliveryCount);
```

Use `Unit` as the response type — a worker pipeline exists to do work, not to return a value. See the [Unit section of the README](https://github.com/msl-armory/plumber#pipelines-with-no-response-unit) for the rationale.

## The middleware

The pipeline breaks each message into three steps — validate it, deserialize its payload, and dispatch it. Each step is a middleware over `RequestContext<QueueMessage, Unit>`, and the pipeline registration below chains them in that order.

Cross-middleware state flows through `context.Data`. A small constants holder keeps the keys consistent between the middleware that writes a value and the one that reads it:

```csharp
internal static class DataKeys
{
    public const string OrderId = "order.id";
}
```

**Validate** rejects malformed messages by short-circuiting — it returns without calling `next`, so nothing downstream runs:

```csharp
using Microsoft.Extensions.Logging;
using Plumber;

internal sealed class ValidateMessageMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<ValidateMessageMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        if (string.IsNullOrWhiteSpace(context.Request.Id))
        {
            logger.LogWarning("rejected message: missing id");
            return;
        }

        await next(context);
    }
}
```

**Deserialize** reads the salient field out of the JSON payload once and stashes it in `context.Data` so the dispatcher doesn't have to re-parse:

```csharp
using Microsoft.Extensions.Logging;
using Plumber;

internal sealed class DeserializePayloadMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<DeserializePayloadMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        if (!context.Request.Payload.TryGetProperty("orderId", out var idElement)
            || idElement.GetString() is not { Length: > 0 } orderId)
        {
            logger.LogWarning("message {MessageId} has no orderId in payload", context.Request.Id);
            return;
        }

        context.Data[DataKeys.OrderId] = orderId;
        await next(context);
    }
}
```

**Dispatch** is the terminal middleware — it routes on `context.Request.Type` and does the work. It never calls `next`, so it sits at the end of the chain:

```csharp
using Microsoft.Extensions.Logging;
using Plumber;

internal sealed class DispatchMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<DispatchMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        _ = context.TryGetValue<string>(DataKeys.OrderId, out var orderId);

        switch (context.Request.Type)
        {
            case "order.created":
                logger.LogInformation("dispatched created: order {OrderId}", orderId);
                break;
            case "order.refunded":
                logger.LogInformation("dispatched refunded: order {OrderId}", orderId);
                break;
            default:
                logger.LogWarning("no handler for type {Type}", context.Request.Type);
                break;
        }

        return Task.CompletedTask;
    }
}
```

## Pipeline registration

This uses the same shape as the ASP.NET Core integration: a static `Configure` method that adds middleware to the host-mode-created handler, plus a singleton registration:

```csharp
internal static class WorkerPipeline
{
    public static RequestHandler<QueueMessage, Unit> Configure(
        RequestHandler<QueueMessage, Unit> handler) =>
        handler
            .Use<ValidateMessageMiddleware>()
            .Use<DeserializePayloadMiddleware>()
            .Use<DispatchMiddleware>();
}
```

In `Program.cs`:

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(sp =>
    WorkerPipeline.Configure(
        RequestHandler.Create<QueueMessage, Unit>(sp)));

builder.Services.AddHostedService<QueueWorker>();

var host = builder.Build();
await host.RunAsync();
```

The handler is a singleton because it's reusable. The middleware dispatch is compiled once at registration time and that compiled delegate is reused for every invocation; each call to `InvokeAsync` creates its own DI scope from the host's `IServiceScopeFactory`, so per-request services are fresh per message. See [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration#why-singleton) for the full lifetime rationale.

## The BackgroundService

The worker resolves the handler from constructor injection (it's a singleton in the host's DI) and an `IMessageSource` that produces messages. `ExecuteAsync` loops until the host signals shutdown, reading messages and invoking the pipeline:

```csharp
public sealed class QueueWorker(
    RequestHandler<QueueMessage, Unit> handler,
    IMessageSource source,
    ILogger<QueueWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("queue worker started");

        await foreach (var message in source.ReadAllAsync(stoppingToken))
        {
            try
            {
                await handler.InvokeAsync(message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // shutdown in progress — let the loop exit.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "failed to handle message {MessageId}", message.Id);
                // continue to the next message; recovery strategy is queue-specific.
            }
        }

        logger.LogInformation("queue worker stopping");
    }
}
```

The `stoppingToken` flows into Plumber as the cancellation token for each call. Middleware that respects cancellation (`context.ThrowIfCanceled`, `context.CancellationToken` passed to async APIs) shuts down promptly when the host signals stop.

## Source-of-work options

There are two common shapes. The first is an in-memory `Channel<T>`, which is the right choice for tests, demos, or any case where another part of the same process produces messages. The second is a real broker; the example shows where to add it.

### In-memory channel

`System.Threading.Channels` gives you a thread-safe producer/consumer queue with backpressure built in:

```csharp
public interface IMessageSource
{
    IAsyncEnumerable<QueueMessage> ReadAllAsync(CancellationToken cancellationToken);
    ValueTask WriteAsync(QueueMessage message, CancellationToken cancellationToken);
}

public sealed class ChannelMessageSource : IMessageSource
{
    private readonly Channel<QueueMessage> channel = Channel.CreateBounded<QueueMessage>(
        new BoundedChannelOptions(capacity: 1024)
        {
            FullMode = BoundedChannelFullMode.Wait,
        });

    public IAsyncEnumerable<QueueMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);

    public ValueTask WriteAsync(QueueMessage message, CancellationToken cancellationToken) =>
        channel.Writer.WriteAsync(message, cancellationToken);
}
```

Register both interfaces against the same singleton instance so producer and consumer share the channel:

```csharp
builder.Services.AddSingleton<ChannelMessageSource>();
builder.Services.AddSingleton<IMessageSource>(sp => sp.GetRequiredService<ChannelMessageSource>());
```

### Real broker

Swap `ChannelMessageSource` for an implementation backed by your actual queue client. The skeleton:

```csharp
public sealed class BrokerMessageSource(
    /* IBrokerClient client */)
    : IMessageSource
{
    public async IAsyncEnumerable<QueueMessage> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            // Pseudocode — swap for your broker client (SQS, Service Bus, RabbitMQ, Kafka).
            // var batch = await client.ReceiveAsync(cancellationToken);
            // foreach (var raw in batch) yield return Map(raw);
            yield break;
        }
    }

    public ValueTask WriteAsync(QueueMessage message, CancellationToken cancellationToken) =>
        // Pseudocode — most workers only consume; producer side is optional.
        ValueTask.CompletedTask;
}
```

Ack/nack semantics live inside the source, not inside Plumber. The handler throws on failure, and the source decides what that means for the underlying queue.

## Graceful shutdown

The host's stop sequence is well-defined: `IHostApplicationLifetime.ApplicationStopping` fires, every `BackgroundService` receives cancellation on its `stoppingToken`, the host waits up to `HostOptions.ShutdownTimeout` (default 30 seconds) for them to return.

Three things to make this work cleanly:

1. **Pass `stoppingToken` to `InvokeAsync`.** The worker example above does this — the token threads into Plumber as `context.CancellationToken` and through to whatever async APIs your middleware calls.

2. **Catch `OperationCanceledException` at the worker boundary.** When the token cancels, the in-flight `InvokeAsync` throws `OperationCanceledException`. The worker should treat that as "shutdown in progress" and exit the loop, not as "the message failed."

3. **Let middleware respect the token.** Long-running middleware (a downstream HTTP call, a database query) should accept `context.CancellationToken` and pass it through. The terminal middleware in Plumber checks cancellation before invoking, so a token cancelled before the chain runs short-circuits cleanly.

If your work is genuinely uninterruptible — a payment that has either committed or it hasn't — wrap the critical section in a try/finally that completes the message regardless. The shutdown timeout exists for exactly this case.

## Error handling

Exceptions from the pipeline propagate out of `InvokeAsync`. The worker's outer try/catch decides what happens next.

The example above logs and continues. That's the right approach for a queue with retry and dead-letter semantics: the broker redelivers after a visibility timeout, and after enough redeliveries, the message moves to the DLQ.

### Retry inside the pipeline

For transient failures you want to handle inline rather than wait for the broker, add a retry middleware near the top of the chain:

```csharp
internal sealed class RetryMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    int maxAttempts,
    TimeSpan baseDelay)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        for (var attempt = 1; attempt <= maxAttempts; ++attempt)
        {
            try
            {
                await next(context);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && IsTransient(ex))
            {
                var delay = baseDelay * Math.Pow(2, attempt - 1);
                await Task.Delay(delay, context.CancellationToken);
            }
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or TimeoutException;
}
```

Register with the constructor parameters:

```csharp
handler.Use<RetryMiddleware>(3, TimeSpan.FromMilliseconds(200));
```

`RetryMiddleware` is a top-of-chain middleware: register it first in `WorkerPipeline.Configure`, above `ValidateMessageMiddleware`, so it wraps validation, deserialize, and dispatch and retries the whole unit of work.

Wrap with an [error boundary](https://github.com/msl-armory/plumber#error-handling) — a top-of-chain middleware that catches and logs everything below it — if you want every exception logged before it reaches the worker. Register the boundary first so it sees everything downstream throws.

## Testing

The pipeline is testable independently of the worker. Both are wired by DI, so you can exercise the middleware chain directly without starting a real `BackgroundService`.

For pipeline-only tests, use `WebApplicationFactory<Program>` if your host is a web app, [PlumberApplicationFactory](PlumberApplicationFactory) for standalone pipelines, or — for a worker host — build a minimal test host:

```csharp
[Fact]
public async Task ValidMessageRunsToCompletionAsync()
{
    var hostBuilder = Host.CreateApplicationBuilder();
    hostBuilder.Services.AddSingleton(sp =>
        WorkerPipeline.Configure(
            RequestHandler.Create<QueueMessage, Unit>(sp)));

    using var host = hostBuilder.Build();
    var handler = host.Services.GetRequiredService<RequestHandler<QueueMessage, Unit>>();

    var message = new QueueMessage(
        Id: "msg-1",
        Type: "order.created",
        Payload: JsonDocument.Parse("""{"orderId": "ord-1"}""").RootElement,
        DeliveryCount: 1);

    // A valid message runs through validate, deserialize, and dispatch without throwing.
    _ = await handler.InvokeAsync(message, TestContext.Current.CancellationToken);
}
```

To assert what the dispatcher did rather than only that the pipeline completed, method-inject a fake service into `DispatchMiddleware` and check it from the test. This is the same method-injection pattern the [webhook recipe](Recipe-Webhook-Receiver) uses for a scoped service.

Worker-level tests — that the worker drains the source, that it exits on cancellation, and that it logs and continues on exceptions — go in a separate test class with a fake `IMessageSource` that you can drive from the test.

For the strategy overview, see [Testing](Testing). For the standalone factory pattern, see [PlumberApplicationFactory](PlumberApplicationFactory).

## Tested against

- .NET 10
- `Microsoft.Extensions.Hosting` 10.0.0
- `MSL.Plumber.Pipeline` 5.*

## See also

- [Recipe-Aspnet-Host-Integration](Recipe-Aspnet-Host-Integration) — the parent pattern; this recipe inherits its DI registration shape
- [Recipe-Sqs-Polling-Console](Recipe-Sqs-Polling-Console) — the non-host variant for standalone console apps
- [Advanced](Advanced) — host-mode internals, custom `TimeProvider`
- [Middleware](Middleware) — middleware reference, including method injection for scoped services
- [Testing](Testing) — testing strategy overview
- [Home](Home)
