using Microsoft.Extensions.Logging;
using Plumber;

namespace MyTool;

internal sealed class LoggingMiddleware<TRequest, TResponse>(
    RequestMiddleware<TRequest, TResponse> next,
    ILogger<LoggingMiddleware<TRequest, TResponse>> logger)
    where TRequest : notnull
{
    public async Task InvokeAsync(RequestContext<TRequest, TResponse> context)
    {
        using var scope = logger.BeginScope("{Command} {RequestId}",
            typeof(TRequest).Name, context.Id);

        logger.LogInformation("started");
        try
        {
            await next(context);
            logger.LogInformation("completed in {ElapsedMs}ms",
                context.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("canceled after {ElapsedMs}ms",
                context.Elapsed.TotalMilliseconds);
            throw;
        }
#pragma warning disable CA1031 // boundary middleware: log and rethrow any unhandled failure so the dispatcher can map it to an exit code
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "failed after {ElapsedMs}ms",
                context.Elapsed.TotalMilliseconds);
            throw;
        }
    }
}
