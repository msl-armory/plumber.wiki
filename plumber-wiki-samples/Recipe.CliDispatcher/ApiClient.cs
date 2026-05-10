using System.Net.Http.Json;

namespace MyTool;

internal sealed class ApiClient(HttpClient http)
{
    public async Task<IReadOnlyList<RecordDto>> FetchAsync(
        string? since,
        CancellationToken cancellationToken)
    {
        var url = since is null ? "records" : $"records?since={Uri.EscapeDataString(since)}";
        var dtos = await http.GetFromJsonAsync<RecordDto[]>(url, cancellationToken);
        return dtos ?? [];
    }
}

internal sealed record RecordDto(string Id, string Payload);
