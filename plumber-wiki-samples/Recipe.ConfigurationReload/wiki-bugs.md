# Wiki bugs — Recipe-Configuration-Reload.md

Differences between the recipe text and this compilable sample, plus strict-build (`TreatWarningsAsErrors=true`, `AnalysisMode=All`) adjustments.

## 1. Self-contained config: temp directory instead of a shipped `appsettings.json`

**Severity:** sample-only divergence; the recipe is correct as written.

The recipe ships `appsettings.json` as content (`CopyToOutputDirectory`) and relies on the default base path, with `CreateBuilder(string[] args)`. To make `dotnet run` self-contained and **repeatable** (no leftover config state between runs, no content-copy base-path subtleties), the sample writes its own `appsettings.json` into a temp directory at startup and threads that directory through `Pipeline.CreateBuilder(string[] args, string configDir)` via `SetBasePath(configDir)`. The temp directory is deleted at the end of the run.

A real app should follow the recipe (ship `appsettings.json`, default base path); the temp-dir indirection exists only to keep the sample hermetic.

## 2. Deterministic reload instead of a manual file edit

**Severity:** sample-only divergence so the run is observable.

The recipe loops over work items and reloads at the top of an iteration when a `reloadRequested` flag is set — you edit `appsettings.json` by hand while it runs. A hand-edit isn't observable in an automated `dotnet run`, so the sample's `Program.cs` does a deterministic two-shot:

1. invoke `"Ada"` → `Hello, Ada!`
2. rewrite the config file (`Greeting` → `Hola`) — stands in for an operator change
3. wait for the `FileSystemWatcher` to fire (with a 3-second timeout fallback so the demo never hangs on watcher timing), then `Reload()`
4. invoke `"Linus"` → `Hola, Linus!`

The `FileSystemWatcher` wiring is real and matches the recipe; the timeout fallback plus the unconditional `Reload()` after the wait guarantee stable output regardless of OS watcher latency. Expected output, every run:

```
Hello, Ada!
configuration reloaded
Hola, Linus!
```

## 3. `Console.WriteLine` → `Console.Out.WriteLineAsync` (CA1849)

**Severity:** strict-build adjustment.

The recipe uses `Console.WriteLine` for readability. In the sample's async top-level statements, `CA1849` ("call async methods when in an async method") flags synchronous `Console.WriteLine`. The sample uses `await Console.Out.WriteLineAsync(...)`. Same fix the CLI-dispatcher sample applied.

## 4. Analyzer suppressions

**Severity:** strict-build adjustments.

- `CA2007` (ConfigureAwait) and `CA1812` (uninstantiated internal class — `GreetingMiddleware` is activated reflectively by Plumber) are suppressed solution-wide in `Directory.Build.props`, mirroring the other recipe samples.
- `Pipeline.Configure`/`Build` carry `IDISP004` suppressions: the fluent `.Use()` returns the same handler instance and ownership transfers to the caller via the return value — the analyzer can't see through the chained return.
- `ReloadableHandler.current` carries an `IDISP008` suppression: the type owns the handler's lifetime, disposing the previous instance in `Reload` and the current one in `Dispose`.

## What this sample adds beyond the wiki (so it's observable)

- A temp-directory config file and the two-shot deterministic reload (item 1, item 2) so a single `dotnet run` shows the greeting change end-to-end.
- Everything else — `GreetingMiddleware`, `Pipeline`, `ReloadableHandler` — matches the recipe verbatim.

## Tested against

- .NET 10
- `MSL.Plumber.Pipeline` 3.x (rebuild-and-swap uses only `AddJsonFile`/`Build`/`Use`/`InvokeAsync`/`Dispose`; no v4-only API)
