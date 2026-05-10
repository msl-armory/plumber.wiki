using System.Text.Json.Serialization;

namespace Webhooks.Api;

// The wiki shows an abstract record with subclasses but does NOT configure
// polymorphic JSON deserialization. Without [JsonDerivedType] attributes (or a
// custom converter) System.Text.Json refuses to deserialize an abstract base.
// We add the discriminator config here so the recipe compiles AND runs.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OrderCreatedPayload), "order.created")]
[JsonDerivedType(typeof(OrderRefundedPayload), "order.refunded")]
internal abstract record WebhookPayload(string Type);

internal sealed record OrderCreatedPayload(string OrderId, decimal Total) : WebhookPayload("order.created");
internal sealed record OrderRefundedPayload(string OrderId, decimal Amount) : WebhookPayload("order.refunded");
