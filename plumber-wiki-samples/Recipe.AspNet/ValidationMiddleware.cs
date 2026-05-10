using Microsoft.Extensions.Logging;
using Plumber;

namespace Webhook.Api;

internal sealed class ValidationMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next,
    ILogger<ValidationMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<ProcessRequest, ProcessResponse> context)
    {
        if (string.IsNullOrWhiteSpace(context.Request.Tenant))
        {
            logger.LogWarning("rejected request {Id}: tenant required", context.Id);
            context.Response = new ProcessResponse(context.Id.ToString(), "rejected");
            return Task.CompletedTask;
        }

        return next(context);
    }
}
