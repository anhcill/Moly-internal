using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record TodaySnapshot(Guid CompanyId, Guid? UserId, string Scope, DateTime GeneratedAtUtc,
        IReadOnlyList<TodayGroup> Groups);
    public sealed record TodayGroup(string Key, string Section, string Label, string Target, bool IsMoney,
        IReadOnlyList<TodayRow> Rows, int Count, decimal Total);
    public sealed record TodayRow(Guid Id, string Title, string Detail, DateTime? AtUtc, decimal? Amount, Guid? AccountId);

    public async Task<TodaySnapshot?> GetTodayAsync(string scope, CancellationToken ct = default)
    {
        var url = $"api/v1/dashboard/today?scope={Uri.EscapeDataString(scope)}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) ClearLastApiError();
            return null;
        }
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TodaySnapshot>>(_jsonOptions, ct);
        if (envelope is not { Success: true, Data: { Groups: not null } data } || data.Scope != scope)
            return null;
        return data;
    }
}
