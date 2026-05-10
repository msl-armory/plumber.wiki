using System.Text.Json;

namespace Webhook.Api;

// The wiki references IMyService/MyService without defining them. To make the sample
// observable end-to-end, we give the service a real method that DispatchMiddleware can
// consume (mirrors the Sample.Cli pattern where ITokenizer feeds TokenizeMiddleware).
internal interface IMyService
{
    string Summarize(string tenant, JsonElement payload);
}

internal sealed class MyService : IMyService
{
    public string Summarize(string tenant, JsonElement payload) =>
        $"tenant={tenant}; payload-kind={payload.ValueKind}; properties={PropertyCount(payload)}";

    private static int PropertyCount(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object
            ? payload.GetPropertyCount()
            : 0;
}
