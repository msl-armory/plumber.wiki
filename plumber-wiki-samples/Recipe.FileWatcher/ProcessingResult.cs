namespace FileWatcherWorker;

internal sealed record ProcessingResult(bool Success, string? ErrorMessage);
