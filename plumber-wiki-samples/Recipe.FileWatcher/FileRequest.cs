namespace FileWatcherWorker;

internal sealed record FileRequest(string Path, FileInfo Info);
