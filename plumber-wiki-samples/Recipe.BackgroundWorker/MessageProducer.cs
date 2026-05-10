using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Queue.Worker;

// Sample addition (not in the wiki): the recipe never shows anything writing to the channel,
// so the worker would sit forever waiting. This producer pumps three demo messages on startup
// — one valid order.created, one valid order.refunded, one with an empty Id so the
// validation middleware can short-circuit it — then signals graceful shutdown so the sample
// is observable end-to-end with a single `dotnet run`.
internal sealed class MessageProducer(
    ChannelMessageSource source,
    IHostApplicationLifetime lifetime,
    ILogger<MessageProducer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var messages = new[]
        {
            new QueueMessage("msg-1", "order.created",  JsonDocument.Parse("""{"orderId":"ord-100","total":42.50}""").RootElement, 1),
            new QueueMessage("msg-2", "order.refunded", JsonDocument.Parse("""{"orderId":"ord-100","amount":10.00}""").RootElement, 1),
            new QueueMessage("",      "order.created",  JsonDocument.Parse("""{"orderId":"ord-101"}""").RootElement,                1),
        };

        foreach (var message in messages)
        {
            await source.WriteAsync(message, stoppingToken);
        }

        logger.LogInformation("producer wrote {Count} message(s)", messages.Length);

        // Give the worker time to drain. In a real broker-backed worker the lifetime is
        // controlled by the host or an external signal; here we just want the demo to exit.
        await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

        logger.LogInformation("producer requesting shutdown");
        lifetime.StopApplication();
    }
}
