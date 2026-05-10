using Plumber;

namespace Webhooks.Api;

internal static class WebhookPipeline
{
    public static RequestHandler<WebhookRequest, WebhookResponse> Configure(
        RequestHandler<WebhookRequest, WebhookResponse> handler) =>
        handler
            .Use<SignatureMiddleware>()
            .Use<ParsePayloadMiddleware>()
            .Use<DispatchMiddleware>();
}
