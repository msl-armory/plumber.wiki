using Plumber;
using Webhook.Api;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IMyService, MyService>();
builder.Services.AddScoped<AppDbContext>();
// Wiki gap: EnrichmentMiddleware injects TimeProvider but the recipe never registers it.
// .NET 10 doesn't auto-register TimeProvider.System; without this line the pipeline activation
// throws InvalidOperationException at the first request. See wiki-bugs.md.
builder.Services.AddSingleton(TimeProvider.System);
// Sample deviation: the wiki adds `AddHttpClient("downstream")` because DispatchMiddleware
// injects IHttpClientFactory. We swap that for IMyService to keep the demo network-free —
// see DispatchMiddleware.cs.

builder.Services.AddProcessingPipeline();

var app = builder.Build();

app.MapPost("/process", async (
    ProcessRequest request,
    RequestHandler<ProcessRequest, ProcessResponse> handler,
    CancellationToken cancellationToken) =>
{
    var response = await handler.InvokeAsync(request, cancellationToken);
    return response is null
        ? Results.Problem("pipeline returned no response", statusCode: 500)
        : Results.Ok(response);
});

app.Run();
