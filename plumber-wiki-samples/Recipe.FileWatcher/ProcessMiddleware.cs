using Microsoft.Extensions.Logging;
using Plumber;

namespace FileWatcherWorker;

internal sealed class ProcessMiddleware(
    RequestMiddleware<FileRequest, ProcessingResult> next,
    ILogger<ProcessMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<FileRequest, ProcessingResult> context)
    {
        if (!context.TryGetValue<Payload>(DataKeys.Payload, out var payload))
        {
            context.Response = new ProcessingResult(false, "payload missing from context");
            return;
        }

        await Task.Delay(TimeSpan.FromMilliseconds(50), context.CancellationToken);
        logger.LogInformation("processed {Id} ({ItemCount} item(s))",
            payload.Id, payload.Items.Length);

        await next(context);
    }
}
