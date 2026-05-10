using Plumber;

namespace Queue.Worker;

internal static class WorkerPipeline
{
    public static RequestHandler<QueueMessage, Unit> Configure(
        RequestHandler<QueueMessage, Unit> handler) =>
        handler
            .Use<ValidateMessageMiddleware>()
            .Use<DeserializePayloadMiddleware>()
            .Use<DispatchMiddleware>();
}
