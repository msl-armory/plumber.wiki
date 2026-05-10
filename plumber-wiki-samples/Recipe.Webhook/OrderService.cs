using Microsoft.Extensions.Logging;

namespace Webhooks.Api;

internal sealed class OrderService(ILogger<OrderService> logger) : IOrderService
{
    public Task HandleCreatedAsync(OrderCreatedPayload payload, CancellationToken cancellationToken)
    {
        logger.LogInformation("order created: {OrderId} total={Total}", payload.OrderId, payload.Total);
        return Task.CompletedTask;
    }

    public Task HandleRefundedAsync(OrderRefundedPayload payload, CancellationToken cancellationToken)
    {
        logger.LogInformation("order refunded: {OrderId} amount={Amount}", payload.OrderId, payload.Amount);
        return Task.CompletedTask;
    }
}
