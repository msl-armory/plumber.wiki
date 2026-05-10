using Microsoft.Extensions.Logging;
using Plumber;

namespace FileWatcherWorker;

internal static class Pipeline
{
    public static RequestHandlerBuilder<FileRequest, ProcessingResult> CreateBuilder(string[] args) =>
        RequestHandlerBuilder.Create<FileRequest, ProcessingResult>(args)
            .AddJsonFile("appsettings.json", optional: true)
            .ConfigureLogging(logging => logging
                .SetMinimumLevel(LogLevel.Information)
                .AddSimpleConsole(o => o.SingleLine = true));

    public static RequestHandler<FileRequest, ProcessingResult> Configure(
        RequestHandler<FileRequest, ProcessingResult> handler,
        string processedDir,
        string failedDir) =>
        handler
            .Use<ArchiveMiddleware>(processedDir, failedDir)
            .Use<ValidateFileMiddleware>()
            .Use<ParseMiddleware>()
            .Use<ProcessMiddleware>();

    public static RequestHandler<FileRequest, ProcessingResult> Build(
        string[] args, string processedDir, string failedDir) =>
        Configure(CreateBuilder(args).Build(), processedDir, failedDir);
}
