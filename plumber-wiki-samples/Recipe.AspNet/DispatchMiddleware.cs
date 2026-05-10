using Microsoft.Extensions.Logging;
using Plumber;

namespace Webhook.Api;

internal sealed class DispatchMiddleware(
    RequestMiddleware<ProcessRequest, ProcessResponse> next)
{
    public async Task InvokeAsync(
        RequestContext<ProcessRequest, ProcessResponse> context,
        AppDbContext db,
        IMyService service,
        ILogger<DispatchMiddleware> logger)
    {
        _ = next;
        // Sample deviation from the wiki: the recipe injects IHttpClientFactory and shows
        // `httpFactory.CreateClient("downstream")` followed by `// ... do work ...`. Without
        // a real downstream service the sample would either need a network dependency or a
        // fake handler. We swap in IMyService — method-injected, scoped via the per-request
        // DI scope — to demonstrate the same point (scoped service consumption inside
        // terminal middleware) without leaving the process.
        var summary = service.Summarize(context.Request.Tenant, context.Request.Payload);
        await db.SaveChangesAsync(context.CancellationToken);

        logger.LogInformation("dispatched {Id}: {Summary}", context.Id, summary);
        context.Response = new ProcessResponse(context.Id.ToString(), summary);
    }
}
