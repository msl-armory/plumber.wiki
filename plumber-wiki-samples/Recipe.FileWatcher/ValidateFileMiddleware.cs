using Plumber;

namespace FileWatcherWorker;

internal sealed class ValidateFileMiddleware(
    RequestMiddleware<FileRequest, ProcessingResult> next)
{
    private static readonly string[] AcceptedExtensions = [".csv", ".json", ".xml"];
    private const long MaxBytes = 50 * 1024 * 1024;

    public async Task InvokeAsync(RequestContext<FileRequest, ProcessingResult> context)
    {
        var info = context.Request.Info;
        info.Refresh();

        if (!info.Exists)
        {
            context.Response = new ProcessingResult(false, "file disappeared before processing");
            return;
        }

        if (!AcceptedExtensions.Contains(info.Extension, StringComparer.OrdinalIgnoreCase))
        {
            context.Response = new ProcessingResult(false, $"unsupported extension {info.Extension}");
            return;
        }

        if (info.Length > MaxBytes)
        {
            context.Response = new ProcessingResult(false, $"file exceeds {MaxBytes:N0} bytes");
            return;
        }

        if (!await IsReadableAsync(info, context.CancellationToken))
        {
            context.Response = new ProcessingResult(false, "file is still locked");
            return;
        }

        await next(context);
    }

    private static async Task<bool> IsReadableAsync(FileInfo info, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; ++attempt)
        {
            try
            {
                await using var stream = info.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
                return true;
            }
            catch (IOException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
            }
        }

        return false;
    }
}
