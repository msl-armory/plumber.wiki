using Microsoft.Extensions.Logging;
using Plumber;
using System.Threading.Channels;

namespace FileWatcherWorker;

internal static class Consumer
{
    public static async Task RunAsync(
        ChannelReader<string> reader,
        RequestHandler<FileRequest, ProcessingResult> handler,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        await foreach (var path in reader.ReadAllAsync(cancellationToken))
        {
            try
            {
                var info = new FileInfo(path);
                var result = await handler.InvokeAsync(new FileRequest(path, info), cancellationToken);
                logger.LogInformation("{Path}: success={Success}", path, result?.Success);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
#pragma warning disable CA1031 // outer loop: log and continue so a single failed file doesn't kill the consumer
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "consumer caught unexpected error for {Path}", path);
            }
        }
    }
}
