using System.Diagnostics.CodeAnalysis;

namespace Webhook.Api;

// CA1515: the recipe text declares this record `public`. Sample mirrors the wiki.
[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Matches the wiki recipe verbatim.")]
public sealed record ProcessResponse(string CorrelationId, string Status);
