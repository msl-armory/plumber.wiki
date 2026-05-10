using System.Text.Json;

namespace Webhooks.Api;

// The wiki's ParsePayloadMiddleware references `JsonOptions.Default` but never
// defines the type. We supply a small holder so the sample compiles. The
// PropertyNameCaseInsensitive option keeps the wiki's JSON property names
// (lowercase orderId/total) deserializable into PascalCase record properties.
internal static class JsonOptions
{
    public static readonly JsonSerializerOptions Default = new(JsonSerializerDefaults.Web);
}
