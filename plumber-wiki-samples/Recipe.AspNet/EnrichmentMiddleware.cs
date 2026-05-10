using Microsoft.Extensions.Logging;
using Plumber;

namespace Webhook.Api;

internal sealed class EnrichmentMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next,
    ILogger<EnrichmentMiddleware> logger,
    TimeProvider clock)
{
    public Task InvokeAsync(RequestContext<ProcessRequest, ProcessResponse> context)
    {
        logger.LogInformation("enriching {Id} at {Now}", context.Id, clock.GetUtcNow());
        return next(context);
    }
}
