using Plumber;

namespace ConfigReload;

internal static class Pipeline
{
    // The recipe's CreateBuilder takes (string[] args) and relies on the default base path.
    // This sample threads an explicit configDir so the demo can manage its own appsettings.json
    // in a temp directory — a self-contained, repeatable run. See wiki-bugs.md.
    public static RequestHandlerBuilder<string, string> CreateBuilder(string[] args, string configDir) =>
        RequestHandlerBuilder.Create<string, string>(args)
            .SetBasePath(configDir)
            .AddJsonFile("appsettings.json", optional: true);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP004:Don't ignore created IDisposable",
        Justification = "fluent .Use() returns the same handler instance; ownership transfers to the caller via the return value")]
    public static RequestHandler<string, string> Configure(RequestHandler<string, string> handler) =>
        handler.Use<GreetingMiddleware>();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP004:Don't ignore created IDisposable",
        Justification = "handler ownership transfers to the caller via the return value")]
    public static RequestHandler<string, string> Build(string[] args, string configDir) =>
        Configure(CreateBuilder(args, configDir).Build());
}
