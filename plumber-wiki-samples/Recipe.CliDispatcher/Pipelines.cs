using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Plumber;
using System.Diagnostics.CodeAnalysis;

namespace MyTool;

[SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP001:Dispose created", Justification = "RequestHandler.Use returns the same instance; the caller wraps the returned handler in a using declaration.")]
internal static class Pipelines
{
    public static async Task<int> RunSyncAsync(string[] args, CancellationToken cancellationToken)
    {
        using var handler = BuildSync(args);
        _ = await handler.InvokeAsync(new SyncRequest(Since: ParseSince(args)), cancellationToken);
        return 0;
    }

    public static async Task<int> RunExportAsync(string[] args, CancellationToken cancellationToken)
    {
        using var handler = BuildExport(args);
        var output = ParseOutput(args) ?? "export.json";
        _ = await handler.InvokeAsync(new ExportRequest(output), cancellationToken);
        return 0;
    }

    public static async Task<int> RunCleanupAsync(string[] args, CancellationToken cancellationToken)
    {
        using var handler = BuildCleanup(args);
        _ = await handler.InvokeAsync(new CleanupRequest(ParseDays(args)), cancellationToken);
        return 0;
    }

    private static RequestHandler<SyncRequest, Unit> BuildSync(string[] args)
    {
        var handler = SharedBuilder<SyncRequest>(args).Build();
        return handler
            .Use<LoggingMiddleware<SyncRequest, Unit>>()
            .Use<SyncMiddleware>();
    }

    private static RequestHandler<ExportRequest, Unit> BuildExport(string[] args)
    {
        var handler = SharedBuilder<ExportRequest>(args).Build();
        return handler
            .Use<LoggingMiddleware<ExportRequest, Unit>>()
            .Use<ExportMiddleware>();
    }

    private static RequestHandler<CleanupRequest, Unit> BuildCleanup(string[] args)
    {
        var handler = SharedBuilder<CleanupRequest>(args).Build();
        return handler
            .Use<LoggingMiddleware<CleanupRequest, Unit>>()
            .Use<CleanupMiddleware>();
    }

    private static RequestHandlerBuilder<TRequest, Unit> SharedBuilder<TRequest>(string[] args)
        where TRequest : notnull =>
        RequestHandlerBuilder.Create<TRequest, Unit>(args)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables("MYTOOL_")
            .ConfigureLogging(logging => logging
                .SetMinimumLevel(LogLevel.Information)
                .AddSimpleConsole(o => o.SingleLine = true))
            .ConfigureServices((services, configuration) =>
            {
                var connection = configuration.GetConnectionString("Default")
                    ?? "Data Source=mytool.db";
                _ = services.AddDbContext<MyDbContext>(o => o.UseSqlite(connection));

                var apiBase = configuration["Api:BaseUrl"]
                    ?? throw new InvalidOperationException("Api:BaseUrl is required");
                _ = services
                    .AddHttpClient<ApiClient>(c => c.BaseAddress = new Uri(apiBase));

                _ = services.Configure<CleanupOptions>(configuration.GetSection("Cleanup"));
            });

    // illustrative arg parsing — replace with System.CommandLine if you need flags
    private static string? ParseSince(string[] args) => GetFlag(args, "--since");

    private static string? ParseOutput(string[] args) => GetFlag(args, "--out");

    private static int? ParseDays(string[] args) =>
        int.TryParse(GetFlag(args, "--days"), out var d) ? d : null;

    private static string? GetFlag(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
