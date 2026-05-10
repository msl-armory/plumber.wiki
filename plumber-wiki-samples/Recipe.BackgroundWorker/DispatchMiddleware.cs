using Microsoft.Extensions.Logging;
using Plumber;

namespace Queue.Worker;

// The wiki references this middleware in WorkerPipeline.Configure but never defines it.
// Filled in following the Sample.Cli ReportMiddleware pattern: read state from context.Data
// that upstream middleware produced, route on context.Request.Type, log a clearly observable
// outcome. Terminal — no next() call.
internal sealed class DispatchMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    ILogger<DispatchMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        _ = next;
        _ = context.TryGetValue<string>(DataKeys.OrderId, out var orderId);

        switch (context.Request.Type)
        {
            case "order.created":
                logger.LogInformation("dispatched created: order {OrderId}", orderId);
                break;
            case "order.refunded":
                logger.LogInformation("dispatched refunded: order {OrderId}", orderId);
                break;
            default:
                logger.LogWarning("no handler for type {Type}", context.Request.Type);
                break;
        }

        return Task.CompletedTask;
    }
}
