using Microsoft.Extensions.Logging;
using Plumber;
using System.Text.Json;

namespace FileWatcherWorker;

internal sealed class ParseMiddleware(
    RequestMiddleware<FileRequest, ProcessingResult> next,
    ILogger<ParseMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<FileRequest, ProcessingResult> context)
    {
        var path = context.Request.Path;
        try
        {
            await using var stream = File.OpenRead(path);
            var payload = await JsonSerializer.DeserializeAsync<Payload>(
                stream, cancellationToken: context.CancellationToken);

            if (payload is null)
            {
                context.Response = new ProcessingResult(false, "payload deserialized as null");
                return;
            }

            context.Data[DataKeys.Payload] = payload;
            await next(context);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "parse failed for {Path}", path);
            context.Response = new ProcessingResult(false, $"parse failed: {ex.Message}");
        }
    }
}
