using Plumber;

namespace Queue.Worker;

// Defined in the wiki under "Retry inside the pipeline" as an opt-in middleware.
// Registered (in the wiki) via:  handler.Use<RetryMiddleware>(3, TimeSpan.FromMilliseconds(200));
// Not currently included in WorkerPipeline.Configure — uncomment the Use<RetryMiddleware>
// line in Pipeline.cs to wire it in at the top of the chain.
internal sealed class RetryMiddleware(
    RequestMiddleware<QueueMessage, Unit> next,
    int maxAttempts,
    TimeSpan baseDelay)
{
    public async Task InvokeAsync(RequestContext<QueueMessage, Unit> context)
    {
        for (var attempt = 1; attempt <= maxAttempts; ++attempt)
        {
            try
            {
                await next(context);
                return;
            }
#pragma warning disable CA1031 // retry middleware: catch all so transient failures get retried; non-transient bubble out via the !IsTransient guard on the final attempt
            catch (Exception ex) when (attempt < maxAttempts && IsTransient(ex))
#pragma warning restore CA1031
            {
                var delay = baseDelay * Math.Pow(2, attempt - 1);
                await Task.Delay(delay, context.CancellationToken);
            }
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or TimeoutException;
}
