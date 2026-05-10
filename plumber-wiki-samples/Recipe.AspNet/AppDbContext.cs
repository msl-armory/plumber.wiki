using System.Diagnostics.CodeAnalysis;

namespace Webhook.Api;

// Stub used by DispatchMiddleware. The wiki references AppDbContext (an EF Core type)
// but does not pull in EF Core; this stand-in keeps the recipe shape without dragging
// EntityFrameworkCore into a sample whose point is the host-mode wiring.
internal sealed class AppDbContext
{
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Real EF Core SaveChangesAsync is an instance method; sample preserves that shape.")]
    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
