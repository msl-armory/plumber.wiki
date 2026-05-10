# Wiki bugs — Recipe-Background-Service-Worker.md

Issues found while building the recipe under strict (`TreatWarningsAsErrors=true`, `AnalysisMode=All`) settings.

## 1. Pipeline references three middleware classes that the recipe never defines

**Severity:** blocking — `WorkerPipeline.Configure` will not compile against the recipe text alone.

The recipe registers a pipeline of three middleware:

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

None of `ValidateMessageMiddleware`, `DeserializePayloadMiddleware`, `DispatchMiddleware` is shown in the recipe. The only middleware actually defined in "The request type" section is `HandleMessageMiddleware`, which is then never used.

This looks like a copy/edit from an earlier draft where the example middleware was renamed from `HandleMessageMiddleware` to a three-stage breakdown, and the implementing classes were never written up. Either:

- show one middleware (`HandleMessageMiddleware`) and have `Configure` call `.Use<HandleMessageMiddleware>()`, or
- show the three named in `Configure`.

**Fix in this sample:** added minimal compile-only stubs (`ValidateMessageMiddleware`, `DeserializePayloadMiddleware`, `DispatchMiddleware`) so the registration matches the wiki verbatim. `HandleMessageMiddleware` is also defined (per the recipe text) but not wired into the chain — you can swap it in if you want a single-middleware pipeline.

## 2. `Program.cs` registers types the recipe never defines

**Severity:** blocking as written; documented and omitted in this sample.

The recipe's `Program.cs` includes:

```csharp
builder.Services.AddSingleton<IMessageStore, SqlMessageStore>();
builder.Services.AddScoped<AppDbContext>();
```

`IMessageStore`, `SqlMessageStore`, and `AppDbContext` are never defined anywhere in the recipe. They show up only in registration. There's also no middleware in the recipe that consumes them, so even if the reader stubbed them out the worker wouldn't exercise them.

These appear to be illustrative-of-DI lines carried over from the parent ASP.NET recipe (which has the same shape with `IMyService`/`AppDbContext`). They aren't required for the worker pattern.

**Fix in this sample:** omitted both lines from `Program.cs` (option #2 of the two suggested in the task brief). Dragging in EF Core just to make `AppDbContext` resolve would distort the sample. A comment in `Program.cs` flags the omission.

## 3. Sample types declared `public` — fails CA1515 under strict build

**Severity:** strict-build adjustment; recipe code as-shown is technically correct C#.

The recipe declares `QueueMessage`, `HandleMessageMiddleware`, `QueueWorker`, `IMessageSource`, `ChannelMessageSource`, and `BrokerMessageSource` as `public`. CA1515 ("types in an executable should not be public") fires on every one because nothing outside the assembly references them.

This is identical in spirit to the FileWatcher recipe's situation (which declared its sample types `internal sealed` from the start) — under Plumber's strict settings, sample apps need `internal sealed` for the bulk of their types.

**Fix in this sample:** changed every recipe-defined type to `internal sealed` (or `internal interface` for `IMessageSource`). The recipe text could mention "types are shown `public` for clarity; in a real worker most would be `internal`."

## 4. `await handler.InvokeAsync(message, stoppingToken);` discards a non-null Task return

**Severity:** strict-build adjustment, IDE0058.

`RequestHandler.InvokeAsync` returns `Task<TResponse?>`. With `TResponse = Unit`, the response is meaningless (`Unit` has exactly one value), but the compiler doesn't know that. IDE0058 flags the unused return value.

**Fix in this sample:** discard explicitly with `_ = await handler.InvokeAsync(...)`. The recipe text could note the discard, or — better — recommend a small wrapper extension `InvokeAndDiscardAsync` for `Unit`-typed pipelines. The Plumber API itself could grow an overload that returns `Task` (no result) when `TResponse == Unit`, but that's a feature request, not a wiki bug.

## 5. Worker `catch (Exception ex)` triggers CA1031

**Severity:** strict-build adjustment.

The worker boundary intentionally catches `Exception` so a single failed message doesn't kill the worker — that's the whole point of the example, and the recipe narrative explains it. CA1031 fires anyway.

**Fix in this sample:** local `#pragma warning disable CA1031` around the `catch (Exception ex)` with a justification comment, mirroring the FileWatcher sample's `Consumer.cs`. Same applies inside `RetryMiddleware`.

## 6. `dotnet format` raises an unhandled `System.NotSupportedException` at the end

**Severity:** environmental; not a wiki bug, but worth noting for anyone building the sample.

After `dotnet format` finishes formatting all files (the "Formatted code file..." lines all appear), the process throws:

```
Unhandled exception: System.NotSupportedException: Changing document properties is not supported
   at Microsoft.CodeAnalysis.Workspace.CheckAllowedProjectChanges(...)
```

This appears to be a `dotnet format` / MSBuildWorkspace bug specific to the .NET 10 SDK — `dotnet format --verify-no-changes` exits cleanly (exit 0) on the same project, and the formatting itself completes successfully. The exception is a no-op for the user's purposes but pollutes the console.

## 7. `RetryMiddleware` example: registered but not part of the configured pipeline

**Severity:** documentation gap.

The wiki defines `RetryMiddleware` and shows `handler.Use<RetryMiddleware>(3, TimeSpan.FromMilliseconds(200));` as a separate snippet, but never integrates it into `WorkerPipeline.Configure`. A reader who wants to see the retry behavior has to figure out where in the chain to put it.

The "Register the boundary first so it sees everything downstream throws" advice for the error boundary near the end of "Error handling" is the right hint, but the recipe never calls out that retry is also a top-of-chain middleware (above validation, deserialize, dispatch).

**Fix in this sample:** `RetryMiddleware` is defined but commented out of `WorkerPipeline.Configure`; a note in `RetryMiddleware.cs` shows where to wire it in.

## 8. `ChannelMessageSource` instance registration shape

**Severity:** observation only — the wiki's pattern is correct but slightly unusual.

The wiki registers:

```csharp
builder.Services.AddSingleton<ChannelMessageSource>();
builder.Services.AddSingleton<IMessageSource>(sp => sp.GetRequiredService<ChannelMessageSource>());
```

This forwards the `IMessageSource` interface to the same singleton instance — correct, and necessary if a producer in the same process wants to hold a `ChannelMessageSource` directly (for `WriteAsync`) while the worker holds the interface. Worth a one-liner comment in the wiki explaining *why* the indirection: shared channel between producer and consumer.

**Fix in this sample:** comment in `Program.cs` explains the indirection.

## What this sample adds beyond the wiki (so it's observable)

The recipe shows the worker shape but doesn't include anything that writes to the channel,
so a reader running the sample as-shown would see the worker start and then sit forever
waiting. To make the sample runnable end-to-end with a single `dotnet run`:

- **`MessageProducer : BackgroundService`** — pumps three demo messages on startup
  (one valid `order.created`, one valid `order.refunded`, and one with an empty `Id` so
  the validation middleware short-circuits it), then calls
  `IHostApplicationLifetime.StopApplication()` so the host exits gracefully.
- **`DataKeys.OrderId`** — channel for cross-middleware state, mirroring the
  `Sample.Cli` pattern.
- **`DeserializePayloadMiddleware`** — replaced the pure pass-through stub with a real
  body that reads `orderId` from `context.Request.Payload` (a `JsonElement`) and stashes
  it via `context.Data[DataKeys.OrderId]` for the dispatcher to consume.
- **`DispatchMiddleware`** — replaced the pure pass-through stub with a switch on
  `context.Request.Type` that logs the dispatch outcome with the order id. Terminal — no
  `next` call.

Run the sample and you'll see (in order): worker started → producer wrote 3 →
`dispatched created: order ord-100` → `dispatched refunded: order ord-100` →
`rejected message: missing id` → producer requesting shutdown → application stopped.

These additions are flagged in code with `// Sample addition (not in the wiki)` /
`// The wiki references this middleware in WorkerPipeline.Configure but never defines it`
comments so it's clear what came from the recipe versus what was filled in to make
the sample observable.

## Tested against

- .NET 10 (SDK 10.0.102)
- Plumber 3.x via `ProjectReference` to `D:\plumber\Plumber\Plumber.csproj`
- `Microsoft.Extensions.Hosting` 10.0.7
- `Microsoft.NET.Sdk` (the recipe's `dotnet new worker` template uses `Microsoft.NET.Sdk.Worker`; both SDKs work and produce identical output for this sample, but `Microsoft.NET.Sdk.Worker` adds a few default items that aren't relevant to the recipe's content)
