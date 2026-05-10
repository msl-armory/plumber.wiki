using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Plumber;
using Queue.Worker;

var builder = Host.CreateApplicationBuilder(args);

// Wiki gap: Program.cs in the recipe also registers IMessageStore/SqlMessageStore and
// AppDbContext, but neither type is defined anywhere in the recipe text. Both lines are
// omitted here — see wiki-bugs.md. The worker pattern itself does not need them; they
// would be consumed by middleware via method injection on InvokeAsync if defined.

// Channel source: register the concrete instance once and forward IMessageSource to the
// same instance so producer (anywhere holding ChannelMessageSource) and consumer (the
// QueueWorker, which takes IMessageSource) share the channel.
builder.Services.AddSingleton<ChannelMessageSource>();
builder.Services.AddSingleton<IMessageSource>(sp => sp.GetRequiredService<ChannelMessageSource>());

builder.Services.AddSingleton(sp =>
    WorkerPipeline.Configure(
        RequestHandler.Create<QueueMessage, Unit>(sp)));

builder.Services.AddHostedService<QueueWorker>();

// Sample addition (not in the wiki): produces three demo messages on startup so the worker
// has something to do. See MessageProducer.cs for the rationale.
builder.Services.AddHostedService<MessageProducer>();

var host = builder.Build();
await host.RunAsync();
