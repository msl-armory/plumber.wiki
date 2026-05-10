namespace Webhooks.Api;

// The wiki's DispatchMiddleware injects IOrderService but never defines it.
// We provide an interface and a no-op implementation so the sample runs.
internal interface IOrderService
{
    Task HandleCreatedAsync(OrderCreatedPayload payload, CancellationToken cancellationToken);
    Task HandleRefundedAsync(OrderRefundedPayload payload, CancellationToken cancellationToken);
}
