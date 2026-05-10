namespace MyTool;

internal sealed record SyncRequest(string? Since);

internal sealed record ExportRequest(string OutputPath);

internal sealed record CleanupRequest(int? OverrideDays);
