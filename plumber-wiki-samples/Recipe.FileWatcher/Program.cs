using FileWatcherWorker;
using Microsoft.Extensions.Logging;

var inboxDir = args.Length > 0 ? args[0] : "inbox";
var processedDir = "processed";
var failedDir = "failed";

using var loggerFactory = LoggerFactory.Create(b => b
    .SetMinimumLevel(LogLevel.Information)
    .AddSimpleConsole(o => o.SingleLine = true));
var watcherLogger = loggerFactory.CreateLogger<InboxWatcher>();
var consumerLogger = loggerFactory.CreateLogger("Consumer");

using var handler = Pipeline.Build(args, processedDir, failedDir);
using var watcher = new InboxWatcher(inboxDir, watcherLogger);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    watcher.Stop();
};

watcher.Start();
consumerLogger.LogInformation("watching {Path}", inboxDir);

try
{
    await Consumer.RunAsync(watcher.Reader, handler, consumerLogger, cts.Token);
}
catch (OperationCanceledException)
{
    consumerLogger.LogInformation("shutdown complete");
}

return 0;
