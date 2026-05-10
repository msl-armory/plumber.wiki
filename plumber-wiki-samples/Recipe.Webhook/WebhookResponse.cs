namespace Webhooks.Api;

internal sealed record WebhookResponse(int StatusCode, object? Body = null)
{
    public static readonly WebhookResponse Ok = new(200);
    public static readonly WebhookResponse Unauthorized = new(401, new { error = "invalid signature" });
    public static readonly WebhookResponse BadRequest = new(400, new { error = "malformed payload" });
}
