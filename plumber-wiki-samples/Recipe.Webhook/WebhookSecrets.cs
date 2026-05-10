namespace Webhooks.Api;

// The wiki references `IOptionsMonitor<WebhookSecrets>` and `secrets.GetSecret(provider)`
// but never defines either. The shape below is the minimal class that
// (a) holds a per-provider secret map, and
// (b) exposes the GetSecret(provider) lookup the middleware calls.
//
// Program.cs binds this from the `Webhooks` configuration section by walking
// the children — the wiki's `Configure<WebhookSecrets>(GetSection("Webhooks"))`
// would not bind a `Webhooks:stripe = "test-secret"` shape into a strongly-typed
// dictionary property out of the box. See Program.cs for the wiring.
internal sealed class WebhookSecrets
{
    public Dictionary<string, string> Providers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? GetSecret(string provider) =>
        Providers.TryGetValue(provider, out var secret) ? secret : null;
}
