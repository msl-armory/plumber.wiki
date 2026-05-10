using Microsoft.EntityFrameworkCore;

namespace MyTool;

internal sealed class Record
{
    public int Id { get; init; }
    public string ExternalId { get; init; } = "";
    public string Payload { get; init; } = "";
    public DateTimeOffset FetchedAt { get; init; }
}

internal sealed class MyDbContext(DbContextOptions<MyDbContext> options)
    : DbContext(options)
{
    public DbSet<Record> Records => Set<Record>();
}
