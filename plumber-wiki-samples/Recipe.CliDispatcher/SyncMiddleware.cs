using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Plumber;

namespace MyTool;

internal sealed class SyncMiddleware(RequestMiddleware<SyncRequest, Unit> next)
{
    public async Task InvokeAsync(
        RequestContext<SyncRequest, Unit> context,
        ApiClient api,
        MyDbContext db,
        ILogger<SyncMiddleware> logger)
    {
        _ = await db.Database.EnsureCreatedAsync(context.CancellationToken);

        var dtos = await api.FetchAsync(context.Request.Since, context.CancellationToken);
        logger.LogInformation("fetched {Count} record(s)", dtos.Count);

        var existing = await db.Records
            .Select(r => r.ExternalId)
            .ToHashSetAsync(context.CancellationToken);

        var fresh = dtos
            .Where(d => !existing.Contains(d.Id))
            .Select(d => new Record
            {
                ExternalId = d.Id,
                Payload = d.Payload,
                FetchedAt = DateTimeOffset.UtcNow,
            })
            .ToList();

        if (fresh.Count > 0)
        {
            db.Records.AddRange(fresh);
            _ = await db.SaveChangesAsync(context.CancellationToken);
        }

        logger.LogInformation("inserted {Count} new record(s)", fresh.Count);

        await next(context);
    }
}
