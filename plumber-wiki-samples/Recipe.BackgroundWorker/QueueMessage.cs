using System.Text.Json;

namespace Queue.Worker;

internal sealed record QueueMessage(
    string Id,
    string Type,
    JsonElement Payload,
    int DeliveryCount);
