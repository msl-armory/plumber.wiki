using Microsoft.Extensions.Logging;
using Plumber;

namespace Queue.Worker;

// The wiki references this middleware in WorkerPipeline.Configure but never defines it.
// This sample fills it in following the Sample.Cli pattern: parse the inbound payload,
// stash the salient field in context.Data so downstream middleware can read it without
// re-parsing.
internal sealed class DeserializePayloadMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<DeserializePayloadMiddleware> logger)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        if (!context.Request.Payload.TryGetProperty("orderId", out var idElement)
            || idElement.GetString() is not { Length: > 0 } orderId)
        {
            logger.LogWarning("message {MessageId} has no orderId in payload", context.Request.Id);
            return;
        }

        context.Data[DataKeys.OrderId] = orderId;
        await next(context);
    }
}
