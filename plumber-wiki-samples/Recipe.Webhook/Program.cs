using Plumber;
using Webhooks.Api;

var builder = WebApplication.CreateBuilder(args);

// The wiki shows `builder.Services.Configure<WebhookSecrets>(builder.Configuration.GetSection("Webhooks"))`
// — that won't populate a dictionary from a flat `Webhooks:<provider> = <secret>`
// section, which is the shape the wiki's test fixture uses. Hand-bind so the
// wiki sample's intent is preserved.
builder.Services.Configure<WebhookSecrets>(opts =>
{
    foreach (var child in builder.Configuration.GetSection("Webhooks").GetChildren())
    {
        if (child.Value is { } value)
        {
            opts.Providers[child.Key] = value;
        }
    }
});

builder.Services.AddScoped<IOrderService, OrderService>();

builder.Services.AddSingleton(sp =>
    WebhookPipeline.Configure(
        RequestHandler.Create<WebhookRequest, WebhookResponse>(sp)));

var app = builder.Build();

app.MapPost("/webhook/{provider}", async (
    string provider,
    HttpRequest http,
    RequestHandler<WebhookRequest, WebhookResponse> handler,
    CancellationToken cancellationToken) =>
{
    using var ms = new MemoryStream();
    await http.Body.CopyToAsync(ms, cancellationToken);

    var headers = http.Headers
        .ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    var request = new WebhookRequest(provider, ms.ToArray(), headers);

    try
    {
        var response = await handler.InvokeAsync(request, cancellationToken);
        return response is null
            ? Results.Problem("pipeline returned no response", statusCode: 500)
            : Results.Json(response.Body, statusCode: response.StatusCode);
    }
#pragma warning disable CA1031 // boundary handler: convert any unhandled exception to a 500 so the provider retries
    catch (Exception ex)
#pragma warning restore CA1031
    {
        app.Logger.LogError(ex, "webhook pipeline failed for {Provider}", provider);
        return Results.Problem(statusCode: 500);
    }
});

app.Run();

// `WebApplicationFactory<Program>` (used by the wiki's test sample) needs the
// generated entry-point class to be partially declared so test projects can
// reference it.
internal partial class Program;
