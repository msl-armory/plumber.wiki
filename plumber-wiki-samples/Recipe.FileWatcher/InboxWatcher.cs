using Microsoft.Extensions.Logging;
using System.Threading.Channels;

namespace FileWatcherWorker;

internal sealed class InboxWatcher : IDisposable
{
    private readonly FileSystemWatcher watcher;
    private readonly Channel<string> channel;
    private readonly ILogger<InboxWatcher> logger;

    public InboxWatcher(string inboxPath, ILogger<InboxWatcher> logger)
    {
        _ = Directory.CreateDirectory(inboxPath);
        this.logger = logger;
        channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

        watcher = new FileSystemWatcher(inboxPath)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            EnableRaisingEvents = false,
        };
        watcher.Created += OnFileEvent;
        watcher.Renamed += OnFileEvent;
    }

    public ChannelReader<string> Reader => channel.Reader;

    public void Start()
    {
        foreach (var existing in Directory.EnumerateFiles(watcher.Path))
        {
            _ = channel.Writer.TryWrite(existing);
        }

        watcher.EnableRaisingEvents = true;
    }

    public void Stop()
    {
        watcher.EnableRaisingEvents = false;
        _ = channel.Writer.TryComplete();
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (!channel.Writer.TryWrite(e.FullPath))
        {
            logger.LogWarning("dropped event for {Path}", e.FullPath);
        }
    }

    public void Dispose()
    {
        watcher.Created -= OnFileEvent;
        watcher.Renamed -= OnFileEvent;
        watcher.Dispose();
    }
}
