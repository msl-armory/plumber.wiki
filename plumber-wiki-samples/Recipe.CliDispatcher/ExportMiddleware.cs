using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Plumber;
using System.Text.Json;

namespace MyTool;

internal sealed class ExportMiddleware(RequestMiddleware<ExportRequest, Unit> next)
{
    public async Task InvokeAsync(
        RequestContext<ExportRequest, Unit> context,
        MyDbContext db,
        ILogger<ExportMiddleware> logger)
    {
        var records = await db.Records
            .OrderBy(r => r.FetchedAt)
            .ToListAsync(context.CancellationToken);

        await using var file = File.Create(context.Request.OutputPath);
        await JsonSerializer.SerializeAsync(file, records, cancellationToken: context.CancellationToken);

        logger.LogInformation("wrote {Count} record(s) to {Path}",
            records.Count, context.Request.OutputPath);

        await next(context);
    }
}
