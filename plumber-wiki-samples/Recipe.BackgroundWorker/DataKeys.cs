namespace Queue.Worker;

// Cross-middleware state goes through context.Data per Plumber's convention.
// The deserialize middleware stashes the parsed orderId; dispatch reads it.
internal static class DataKeys
{
    public const string OrderId = "order.id";
}
