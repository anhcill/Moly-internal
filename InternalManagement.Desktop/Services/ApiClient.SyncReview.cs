using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record SyncGap(string Source, Guid Id, string Reason, decimal Expected, decimal Recorded)
    {
        public decimal Difference => Recorded - Expected;
        public string Code => Id.ToString("N")[..10].ToUpperInvariant();
    }
    public sealed record SyncReview(DateTime GeneratedAt, DateTime? LastSync, int Unresolved, int Pending,
        int BankMatched, int BankTotal, int Unclassified, int Reviewed, int Exceptions,
        int ReportsProcessed, int? LagSeconds, IReadOnlyList<SyncGap> Rows);

    public async Task<SyncReview> GetSyncReviewAsync(CancellationToken ct)
    {
        using var response = await SendWithRefreshAsync(
            () => _httpClient.GetAsync("api/v1/system/sync/operations", ct), ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<ApiEnvelope<SyncReview>>(_jsonOptions, ct);
        return result is { Success: true, Data: { } data } ? data :
            throw new InvalidOperationException("Không tải được đối soát đồng bộ.");
    }
}
