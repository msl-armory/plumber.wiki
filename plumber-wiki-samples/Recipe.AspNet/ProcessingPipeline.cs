using Plumber;

namespace Webhook.Api;

internal static class ProcessingPipeline
{
    public static RequestHandler<ProcessRequest, ProcessResponse> Configure(
        RequestHandler<ProcessRequest, ProcessResponse> handler) =>
        handler
            .Use<ValidationMiddleware>()
            .Use<EnrichmentMiddleware>()
            .Use<DispatchMiddleware>();
}
