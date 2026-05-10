using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Plumber;

namespace Queue.Worker;

internal sealed class QueueWorker(
    RequestHandler<QueueMessage, Unit> handler,
    IMessageSource source,
    ILogger<QueueWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("queue worker started");

        await foreach (var message in source.ReadAllAsync(stoppingToken))
        {
            try
            {
                _ = await handler.InvokeAsync(message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // shutdown in progress — let the loop exit.
                break;
            }
#pragma warning disable CA1031 // worker boundary: log and continue so a single failed message doesn't stop the worker; broker-level retry/DLQ handles recovery
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "failed to handle message {MessageId}", message.Id);
                // continue to the next message; recovery strategy is queue-specific.
            }
        }

        logger.LogInformation("queue worker stopping");
    }
}
