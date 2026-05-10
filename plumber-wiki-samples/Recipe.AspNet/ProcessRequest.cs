using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Webhook.Api;

// CA1515: the recipe text declares this record `public`. Sample mirrors the wiki.
[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Matches the wiki recipe verbatim.")]
public sealed record ProcessRequest(string Tenant, JsonElement Payload);
