# Wiki bugs — Recipe-File-Watcher.md

Issues found while building the recipe under strict (`TreatWarningsAsErrors=true`, `AnalysisMode=All`) settings.

## 1. `ArchiveMiddleware` constructors are broken

**Fixed in the wiki (2026-06-25):** Rewrote `ArchiveMiddleware` as a single primary-constructor class taking `(next, logger, processedDir, failedDir)`, matching the other middleware, so `next`/`logger` resolve in `InvokeAsync`.

## 2. Other middleware classes use primary-constructor syntax — fine, but inconsistent

`ValidateFileMiddleware`, `ParseMiddleware`, and `ProcessMiddleware` are all declared as primary-constructor classes:

```csharp
internal sealed class ValidateFileMiddleware(
    RequestMiddleware<FileRequest, ProcessingResult> next,
    ILogger<ValidateFileMiddleware> logger)
{
    ...
}
```

That's fine — and that's what makes `await next(context)` and `logger.LogX(...)` resolve inside their `InvokeAsync` bodies. The bug above is that `ArchiveMiddleware` *should* have followed the same shape but didn't.

Recommend rewriting `ArchiveMiddleware` to match — it's the simplest readable fix and keeps every middleware in the recipe consistent.

## 3. `Console.CancelKeyPress` registers a non-null handler — minor

Not a bug, but worth noting: the cancel handler captures `cts` and `watcher`. If the recipe text is run as-is in a real codebase under stricter analyzers, `IDISP013` (await Task) and similar may flag the lambda. None fired in this build.

## 4. Build-strictness adjustments (applies to all sample recipes, not specific to file-watcher)

These aren't wiki bugs — they're stricter-build adjustments needed when the sample inherits Plumber's gold-standard project settings. Worth noting in wiki text or as a "tested under strict build" footnote so readers don't bounce off:

- `CA1812` fires on every middleware class because Plumber instantiates them reflectively. Suppress with `<NoWarn>$(NoWarn);CA1812</NoWarn>` (mirrors `Plumber.Tests.csproj`).
- `CA2007` and `CA1308` are the same standing suppressions Plumber itself applies.
- `IDE0058` flags `Directory.CreateDirectory(...)` because `DirectoryInfo` is unused. Discard with `_ = Directory.CreateDirectory(path);` at the call site.
- `dotnet format` will rewrite imports (system imports first matters for `editorconfig`) and any LF line endings to CRLF. Run `dotnet format` after first build.

## Tested against

- .NET 10
- Plumber 5.1.0 via `ProjectReference` to `D:\plumber\Plumber\Plumber.csproj`
- `Microsoft.Extensions.Logging.Console` 10.0.7
