namespace Webhooks.Api;

internal sealed record WebhookRequest(
    string Provider,
    ReadOnlyMemory<byte> Body,
    IReadOnlyDictionary<string, string> Headers);
