using Plumber;

namespace ConfigReload;

// Owns the current handler and rebuilds it on demand. The reference swap is atomic; disposal of
// the previous handler relies on the caller's quiescence guarantee (see Reload).
internal sealed class ReloadableHandler(Func<RequestHandler<string, string>> build) : IDisposable
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP008:Don't assign member with injected and created disposables",
        Justification = "this type owns the handler's lifetime; the previous instance is disposed in Reload and the current one in Dispose")]
    private RequestHandler<string, string> current = build();

    public Task<string?> InvokeAsync(string request, CancellationToken cancellationToken) =>
        Volatile.Read(ref current).InvokeAsync(request, cancellationToken);

    // Build a fresh handler (re-reads config) and swap it in. Call this at a quiescent point —
    // no request in flight against the current handler — because the old handler is disposed
    // immediately. For a one-at-a-time loop, "between iterations" is quiescent by construction.
    public void Reload()
    {
        var next = build();
        var previous = Interlocked.Exchange(ref current, next);
        previous.Dispose();
    }

    public void Dispose() => current.Dispose();
}
