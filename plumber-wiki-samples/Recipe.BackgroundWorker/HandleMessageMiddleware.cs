using Microsoft.Extensions.Logging;
using Plumber;

namespace Queue.Worker;

internal sealed class HandleMessageMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<HandleMessageMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        logger.LogInformation(
            "handling message {MessageId} of type {Type}",
            context.Request.Id,
            context.Request.Type);

        // ... do work ...

        await next(context);
    }
}
