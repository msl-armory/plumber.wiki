using Microsoft.Extensions.Logging;
using Plumber;

namespace Queue.Worker;

// Wiki gap: the recipe references this middleware in WorkerPipeline.Configure but never defines it.
// Minimal compile-only stub so the pipeline registration matches the wiki verbatim.
internal sealed class ValidateMessageMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<ValidateMessageMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        if (string.IsNullOrWhiteSpace(context.Request.Id))
        {
            logger.LogWarning("rejected message: missing id");
            return;
        }

        await next(context);
    }
}
