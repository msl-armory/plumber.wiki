using Microsoft.Extensions.Configuration;
using Plumber;

namespace ConfigReload;

internal sealed class GreetingMiddleware(RequestMiddleware<string, string> next)
{
    // IConfiguration is method-injected from the per-request scope, so it's whatever the
    // current handler was built with. Rebuild the handler and this reads the new value.
    public Task InvokeAsync(RequestContext<string, string> context, IConfiguration configuration)
    {
        var greeting = configuration["Greeting"] ?? "Hello";
        context.Response = $"{greeting}, {context.Request}!";
        return next(context);
    }
}
