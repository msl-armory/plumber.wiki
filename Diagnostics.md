# Diagnostics

`MSL.Plumber.Diagnostics` adds two middleware that instrument a request as it flows through the pipeline — a tracing span and a set of metrics, emitted through the BCL `ActivitySource` and `Meter` primitives. It carries no OpenTelemetry SDK dependency: the middleware records to `System.Diagnostics`, and you add the OpenTelemetry SDK to collect and export the data.

This page covers wiring it up and what it emits. The full options surface lives on [Diagnostics options](Diagnostics-Options).

## Install

```bash
dotnet add package MSL.Plumber.Diagnostics
```

The package targets .NET 10 and references the core `MSL.Plumber.Pipeline` package. It depends on no OpenTelemetry package — instrumentation flows through the in-box `System.Diagnostics.ActivitySource` and `System.Diagnostics.Metrics.Meter`.

## Wiring it up

Registration splits across the builder and the handler, the same way as the [Serilog extension](Serilog-Extensions): `AddPlumberDiagnostics` registers the options the middleware resolve, and the `Use*` methods add the middleware to the pipeline.

```csharp
using Plumber;
using Plumber.Diagnostics;

using var handler = RequestHandlerBuilder.Create<MyRequest, MyResponse>()
    .ConfigureServices((services, _) =>
        services.AddPlumberDiagnostics<MyRequest, MyResponse>())
    .Build()
    .UseRequestDiagnostics()
    .Use<ValidationMiddleware>()
    .Use<ProcessingMiddleware>();

var response = await handler.InvokeAsync(request);
```

Three `Use*` methods register the middleware:

- `UseRequestTracing` — the span only.
- `UseRequestMetrics` — the metrics only.
- `UseRequestDiagnostics` — both, tracing then metrics.

`AddPlumberDiagnostics<TRequest, TResponse>` registers the `IOptions` infrastructure for both option types, which is what makes the parameterless `Use*` overloads self-sufficient. In the [CreateBuilder/Configure pattern](Building-A-Pipeline#the-createbuilderconfigure-pattern), `AddPlumberDiagnostics` belongs in `CreateBuilder` and the `Use*` call in `Configure`.

The request and response types are constrained `notnull` — any non-null value or reference type works, including value-type requests such as `int` or a `struct` event. (Through v5 these extensions constrained `TRequest : class` and excluded value-type requests; v6 relaxed that to match the core pipeline.)

## Collecting the telemetry

The middleware emit on an `ActivitySource` and `Meter` both named `Plumber.Diagnostics`, exposed as `PlumberDiagnostics.ActivitySourceName` and `PlumberDiagnostics.MeterName`. Nothing is exported until an OpenTelemetry SDK provider subscribes to them. In a host-free app, build the providers eagerly so their listeners are active before the first request:

```csharp
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Plumber.Diagnostics;

using var tracerProvider = Sdk.CreateTracerProviderBuilder()
    .AddSource(PlumberDiagnostics.ActivitySourceName)
    .AddConsoleExporter()
    .Build();

using var meterProvider = Sdk.CreateMeterProviderBuilder()
    .AddMeter(PlumberDiagnostics.MeterName)
    .AddConsoleExporter()
    .Build();
```

In a hosted app, `AddSource(PlumberDiagnostics.ActivitySourceName)` and `AddMeter(PlumberDiagnostics.MeterName)` on the host's `AddOpenTelemetry().WithTracing(...)`/`.WithMetrics(...)` do the same. Replace the console exporter with OTLP or another exporter to send the data elsewhere.

## Where it sits in the pipeline

Register the `Use*` call first, as the outermost middleware. The span and metrics then wrap the whole pipeline, so the span duration and the recorded request count cover every downstream step, including exceptions thrown beneath. Elapsed time on the metrics comes from `context.Elapsed`, measured from the start of the request (see [Request lifecycle](Request-Lifecycle)).

## What it emits

The tracing middleware starts one `Activity` per request, named by `OperationName` (default `Plumber.HandleRequest`):

- Default tags `request.id`, `request.type`, `request.elapsed_ms`, and `response.type`, controlled by `AddDefaultAttributes`.
- Status `Ok` on success; `Error` with the exception recorded as a span event on failure, controlled by `RecordException`.
- A failure rethrows unless you set `ThrowOnException` to `false`.

When no listener samples the source, `StartActivity` returns null and the middleware passes the request through without doing work — no overhead when tracing is off.

The metrics middleware records three instruments, each tagged with `request.type`:

- `plumber.requests.count` — a counter of requests processed.
- `plumber.requests.duration` — a histogram of request duration in milliseconds, tagged `success`.
- `plumber.requests.errors` — a counter of failed requests.

The default instruments are controlled by `AddDefaultMetrics`; a failure rethrows unless `ThrowOnException` is `false`.

### Cancellation

A cancelled or timed-out request arrives at the middleware as an `OperationCanceledException` — Plumber surfaces both caller cancellation and a pipeline timeout that way. Both middleware treat it as an expected outcome, not a defect:

- the span stays `Unset`, with no exception event;
- the metrics keep it out of `plumber.requests.errors` and the duration histogram, and the `RecordCustomMetrics` hook does not fire;
- it still counts in `plumber.requests.count` as an attempt.

`ThrowOnException` governs whether the cancellation propagates, the same as any other exception. The caller still owns timeout handling — Plumber rethrows a timeout to the caller as `TimeoutException`.

## Enriching

Add to the span through `EnrichSpan`, and record your own measurements through `RecordCustomMetrics`:

```csharp
handler.UseRequestDiagnostics(
    tracing => tracing.EnrichSpan = (activity, context) =>
        activity.SetTag("tenant.id", context.Request.TenantId),
    metrics => metrics.RecordCustomMetrics = (context, succeeded) =>
        myCounter.Add(1, new KeyValuePair<string, object?>("succeeded", succeeded)));
```

`EnrichSpan` runs against the live `Activity` before the span closes. `RecordCustomMetrics` runs once per request in a `finally`, with a `bool` that reports whether the request succeeded.

## Configuring

Three ways to supply the [options](Diagnostics-Options), matching the Serilog extension:

- At registration — pass `configureTracing` and `configureMetrics` to `AddPlumberDiagnostics`.
- Inline on the middleware — pass an `Action<RequestTracingOptions<TRequest, TResponse>>` or `Action<RequestMetricsOptions<TRequest, TResponse>>` to the `Use*` method. Inline options take precedence over anything in the container.
- From the container — register `Configure<RequestTracingOptions<MyRequest, MyResponse>>(...)` in `ConfigureServices` and call the parameterless `Use*` overload. The middleware resolves them as `IOptions<T>`.

With nothing configured, the middleware run on the defaults baked into `RequestTracingOptions` and `RequestMetricsOptions`.

## See also

- [Diagnostics options](Diagnostics-Options) — the full options surface for tracing and metrics
- [Serilog Extensions](Serilog-Extensions) — per-request structured logging, which stamps the same trace and span ids
- [Request lifecycle](Request-Lifecycle) — `RequestContext`, `Elapsed`, `Id`, and the cancellation token the middleware honor
- [Middleware](Middleware) — `Use<T>` registration and pipeline ordering
