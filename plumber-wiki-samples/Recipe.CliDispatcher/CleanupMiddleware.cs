using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plumber;

namespace MyTool;

internal sealed class CleanupMiddleware(RequestMiddleware<CleanupRequest, Unit> next)
{
    public async Task InvokeAsync(
        RequestContext<CleanupRequest, Unit> context,
        MyDbContext db,
        IOptions<CleanupOptions> options,
        ILogger<CleanupMiddleware> logger)
    {
        var days = context.Request.OverrideDays ?? options.Value.RetentionDays;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);

        var deleted = await db.Records
            .Where(r => r.FetchedAt < cutoff)
            .ExecuteDeleteAsync(context.CancellationToken);

        logger.LogInformation("deleted {Count} record(s) older than {Cutoff:O}",
            deleted, cutoff);

        await next(context);
    }
}
