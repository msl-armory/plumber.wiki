# Wiki bugs — Recipe-Cli-Multi-Command-Dispatcher.md

Issues found while building the recipe under strict (`TreatWarningsAsErrors=true`, `AnalysisMode=All`) settings.

## 1. Testing example references an undefined `SharedSyncBuilder`

**Severity:** blocking for the testing snippet — the recipe references a method that doesn't exist anywhere else in the recipe.

The Testing section shows:

```csharp
using var factory = new PlumberApplicationFactory<SyncRequest, Unit>(
        args => Pipelines.SharedSyncBuilder(args),
        ...
```

but the production code in the recipe only defines `Pipelines.SharedBuilder<TRequest>` (generic) and the private build helpers `BuildSync` / `BuildExport` / `BuildCleanup`. There is no `SharedSyncBuilder` method. The closest match is `SharedBuilder<SyncRequest>(args)`, which would have to be made `internal` (or `public`) and called with the explicit type argument.

The trailing paragraph hints at this — *"Expose `SharedBuilder<TRequest>` (or a per-command flavor of it) as `internal`…"* — but the code sample one paragraph earlier still calls a method that doesn't exist. The two sentences disagree.

**Fix in the wiki:** either add a per-command `internal` helper:

```csharp
internal static RequestHandlerBuilder<SyncRequest, Unit> SharedSyncBuilder(string[] args) =>
    SharedBuilder<SyncRequest>(args);
```

or change the test snippet to call `Pipelines.SharedBuilder<SyncRequest>(args)` directly (and bump the helper's visibility from `private` to `internal`).

The Testing section is out of scope for this sample, so no fix was applied here — flagged for the wiki only.

**Fixed in the wiki (2026-06-12):** the snippet now calls `Pipelines.SharedBuilder<SyncRequest>(args)` and the trailing paragraph notes the `private` → `internal` visibility bump.

## 1b. Testing example's closing assertion was uncompilable and semantically wrong

**Severity:** blocking for the testing snippet.

The same Testing snippet ended with:

```csharp
await using var scope = factory.CreateHandler();
// assert against the database via a fresh scope
```

Three problems: `await using` did not compile against Plumber 3.x (`RequestHandler` gained `IAsyncDisposable` only in v4); `CreateHandler()` returns the factory-owned cached handler, so disposing it breaks any later `factory.InvokeAsync` in the test; and neither the factory nor the handler exposes a service provider, so there is no "fresh scope" to resolve `MyDbContext` from.

**Fixed in the wiki (2026-06-12):** the assertion now constructs a fresh `MyDbContext` over the test's own open in-memory `SqliteConnection` and counts rows; the connection is `await using`-scoped.

## 2. `BuildSync` / `BuildExport` / `BuildCleanup` chains trip `IDISP001` / `IDISP004`

**Severity:** blocking under strict-build settings — recipe code as written won't compile when `IDisposableAnalyzers` is on.

The recipe writes each build helper as a single chained expression:

```csharp
private static RequestHandler<SyncRequest, Unit> BuildSync(string[] args) =>
    SharedBuilder<SyncRequest>(args)
        .Build()
        .Use<LoggingMiddleware<SyncRequest, Unit>>()
        .Use<SyncMiddleware>();
```

`Build()` returns an `IDisposable` (`RequestHandler<,>`). `Use<T>()` returns the same instance for chaining, but `IDisposableAnalyzers` can't see through the fluent return and assumes the disposable is leaked (`IDISP004` on the chained expression form, `IDISP001` on the split-statement form).

**Fix in this sample:** split the chain into two statements (`var handler = ...Build(); return handler.Use<...>().Use<...>();`) and apply `[SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP001:Dispose created", ...)]` at the class level — the disposable is correctly owned by the caller via `using var handler = BuildSync(args)`. See the top of `Pipelines.cs`. This is an analyzer false positive on Plumber's fluent surface, not a recipe error per se, but the recipe's chain shape provokes it.

## 3. `Console.Error.WriteLine` in async catch trips `CA1849`

**Severity:** blocking under strict-build settings.

The recipe's `Program.cs` catch handler:

```csharp
catch (OperationCanceledException)
{
    Console.Error.WriteLine("canceled");
    return 130;
}
```

`CA1849` (don't synchronously block in async methods) flags the `WriteLine` call because the surrounding top-level statements are an async context. The same call inside the `static int UnknownCommand(string)` local function does *not* trip it, because that local function isn't async.

**Fix in this sample:** changed to `await Console.Error.WriteLineAsync("canceled")`. Worth noting in the wiki text — the asymmetry (async-context vs sync-local-function for the same API call) reads as inconsistent at first glance.

## 4. `LoggingMiddleware<TRequest, TResponse>` works fine, but `CA1031` fires on the catch-all

**Severity:** blocking under strict-build settings.

The generic `LoggingMiddleware` has a `catch (Exception ex)` block to log-and-rethrow before any per-command middleware sees the failure. `CA1031` (do not catch general exception types) fires on it.

This is the standard "boundary middleware" pattern — the recipe's own narrative justifies it ("convert any unhandled exception into a failure result" in the file-watcher recipe; the logging-and-rethrow shape here is morally identical). The cleanest fix is a localized `#pragma warning disable CA1031` around the catch with a justifying comment. Not strictly a wiki bug, but the recipe should mention the suppression so readers don't bounce off the analyzer.

The generic-over-`(TRequest, TResponse)` shape itself works as advertised — Plumber's `Use<T>()` resolves the generic instantiation through the middleware factory without complaint, with the `where TRequest : notnull` constraint matching Plumber's own.

## 5. Inconsistent `Console.WriteLine` surfaces in `PrintHelp`

**Severity:** stylistic — does not block build.

`PrintHelp` uses `Console.WriteLine` (synchronous, non-async local function — fine), while the catch handler had to switch to `Console.Error.WriteLineAsync`. The recipe doesn't note that the choice depends on whether the call site is in async context. Worth a one-line caveat in the wiki, especially since most readers will copy-paste both.

## 6. Build-strictness adjustments (applies to all sample recipes)

These aren't wiki bugs — they're stricter-build adjustments needed when the sample inherits Plumber's gold-standard project settings. Worth noting in wiki text or as a "tested under strict build" footnote so readers don't bounce off:

- `CA1812` fires on every middleware class because Plumber instantiates them reflectively. Suppress with `<NoWarn>$(NoWarn);CA1812</NoWarn>` (mirrors `Plumber.Tests.csproj`).
- `CA2007` and `CA1308` are the same standing suppressions Plumber itself applies.
- `CA1848` (LoggerMessage source generators) is suppressed project-wide; sample logging stays readable.
- `IDISP001` / `IDISP004` need a class-level suppression on `Pipelines` because of the fluent `Use<T>()` chain (see bug 2).
- `CA1031` needs a localized `#pragma` around `LoggingMiddleware`'s catch-all (see bug 4).
- Discard `Task<int>` returns from `InvokeAsync` with `_ = await ...` — the recipe drops the response.
- Discard `IServiceCollection` returns from registration calls (`AddDbContext`, `AddHttpClient`, `Configure`, `EnsureCreatedAsync`, `SaveChangesAsync`) with `_ =` — `IDE0058` is part of the strict ruleset.
- `dotnet format` after `dotnet build` reorders some `using` directives (`System.*` first) — run it once before committing.

## Tested against

- .NET 10
- Plumber 3.x via `ProjectReference` to `D:\plumber\Plumber\Plumber.csproj`
- `Microsoft.EntityFrameworkCore.Sqlite` 10.0.7
- `Microsoft.EntityFrameworkCore.Design` 10.0.7
- `Microsoft.Extensions.Http` 10.0.7
- `Microsoft.Extensions.Logging.Console` 10.0.7
