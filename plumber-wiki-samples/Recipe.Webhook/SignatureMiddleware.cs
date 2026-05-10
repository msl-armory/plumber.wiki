using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plumber;
using System.Security.Cryptography;
using System.Text;

namespace Webhooks.Api;

internal sealed class SignatureMiddleware(
    RequestMiddleware<WebhookRequest, WebhookResponse> next,
    ILogger<SignatureMiddleware> logger,
    IOptionsMonitor<WebhookSecrets> secrets)
{
    public Task InvokeAsync(RequestContext<WebhookRequest, WebhookResponse> context)
    {
        var provider = context.Request.Provider;
        var secret = secrets.CurrentValue.GetSecret(provider);
        if (secret is null)
        {
            logger.LogWarning("no secret configured for provider {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        if (!context.Request.Headers.TryGetValue("X-Signature", out var sent))
        {
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        var expected = ComputeHmac(secret, context.Request.Body.Span);
        // Convert.FromHexString throws FormatException on a non-hex header — the
        // wiki snippet doesn't guard against it. We catch and treat malformed
        // hex as a signature mismatch (still 401) so a hostile sender can't
        // bring the endpoint down with garbage in X-Signature.
        byte[] actual;
        try
        {
            actual = Convert.FromHexString(sent);
        }
        catch (FormatException)
        {
            logger.LogWarning("malformed signature header for {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            logger.LogWarning("signature mismatch for {Provider}", provider);
            context.Response = WebhookResponse.Unauthorized;
            return Task.CompletedTask;
        }

        return next(context);
    }

    private static byte[] ComputeHmac(string secret, ReadOnlySpan<byte> body)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        return HMACSHA256.HashData(key, body);
    }
}
