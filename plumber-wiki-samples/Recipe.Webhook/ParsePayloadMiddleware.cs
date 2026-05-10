using Microsoft.Extensions.Logging;
using Plumber;
using System.Text.Json;

namespace Webhooks.Api;

internal sealed class ParsePayloadMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next,
    ILogger<ParsePayloadMiddleware> logger)
{
    public Task InvokeAsync(RequestContext<WebhookRequest, WebhookResponse> context)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<WebhookPayload>(
                context.Request.Body.Span,
                JsonOptions.Default);

            if (payload is null)
            {
                context.Response = WebhookResponse.BadRequest;
                return Task.CompletedTask;
            }

            context.Data[WebhookDataKeys.Payload] = payload;
            return next(context);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "malformed webhook body");
            context.Response = WebhookResponse.BadRequest;
            return Task.CompletedTask;
        }
    }
}
