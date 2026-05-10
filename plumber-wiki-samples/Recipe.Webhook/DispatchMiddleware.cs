using Plumber;

namespace Webhooks.Api;

internal sealed class DispatchMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next)
{
    public async Task InvokeAsync(
        RequestContext<WebhookRequest, WebhookResponse> context,
        IOrderService orders)
    {
        if (!context.TryGetValue<WebhookPayload>(WebhookDataKeys.Payload, out var payload))
        {
            context.Response = WebhookResponse.BadRequest;
            return;
        }

        switch (payload)
        {
            case OrderCreatedPayload created:
                await orders.HandleCreatedAsync(created, context.CancellationToken);
                break;
            case OrderRefundedPayload refunded:
                await orders.HandleRefundedAsync(refunded, context.CancellationToken);
                break;
            default:
                // unknown payload — ack so the provider stops retrying.
                break;
        }

        context.Response = WebhookResponse.Ok;
        await next(context);
    }
}
