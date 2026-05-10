using Microsoft.Extensions.DependencyInjection;
using Plumber;
using System.Diagnostics.CodeAnalysis;

namespace Webhook.Api;

internal static class PipelineRegistration
{
    // IDISP004: the singleton-registered handler's lifetime is owned by the host's
    // ServiceProvider, which disposes it on shutdown. See "Disposal semantics" in the recipe.
    [SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP004:Don't ignore created IDisposable", Justification = "Host DI container owns the handler's lifetime.")]
    public static IServiceCollection AddProcessingPipeline(this IServiceCollection services) =>
        services.AddSingleton(sp =>
            ProcessingPipeline.Configure(
                RequestHandler.Create<ProcessRequest, ProcessResponse>(sp)));
}
