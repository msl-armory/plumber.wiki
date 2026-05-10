using Microsoft.Extensions.Logging;
using Plumber;

namespace FileWatcherWorker;

internal sealed class ArchiveMiddleware
{
    private readonly RequestMiddleware<FileRequest, ProcessingResult> next;
    private readonly ILogger<ArchiveMiddleware> logger;
    private readonly string processedDir;
    private readonly string failedDir;

    public ArchiveMiddleware(
        RequestMiddleware<FileRequest, ProcessingResult> next,
        ILogger<ArchiveMiddleware> logger,
        string processedDir,
        string failedDir)
    {
        this.next = next;
        this.logger = logger;
        this.processedDir = processedDir;
        this.failedDir = failedDir;
        _ = Directory.CreateDirectory(processedDir);
        _ = Directory.CreateDirectory(failedDir);
    }

    public async Task InvokeAsync(RequestContext<FileRequest, ProcessingResult> context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // boundary middleware: convert any unhandled exception into a failure result so the file routes to failed/
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "processing threw for {Path}", context.Request.Path);
            context.Response = new ProcessingResult(false, ex.Message);
        }

        var result = context.Response ?? new ProcessingResult(false, "no response");
        var destination = result.Success ? processedDir : failedDir;
        var target = Path.Combine(destination, Path.GetFileName(context.Request.Path));

        try
        {
            File.Move(context.Request.Path, target, overwrite: true);
            if (!result.Success && result.ErrorMessage is not null)
            {
                await File.WriteAllTextAsync(
                    target + ".error", result.ErrorMessage, context.CancellationToken);
            }
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "failed to move {Path} to {Target}", context.Request.Path, target);
        }
    }
}
