using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record DashboardSummaryItem(
        string Scope,
        int Year,
        DateTime GeneratedAtUtc,
        CompanyFinancialOverviewItem? FinanceOverview,
        IReadOnlyList<DashboardMonthlyCashFlowItem>? MonthlyCashFlow,
        DashboardSyncSummaryItem? Sync,
        PaginatedData<DeadLetterItem>? DeadLetters,
        DashboardPeopleSummaryItem? People,
        AttendanceSummaryItem? Attendance,
        DashboardEducationSummaryItem? Education,
        DashboardFashionSummaryItem? Fashion);

    public sealed record DashboardMonthlyCashFlowItem(
        int MonthNumber,
        decimal ActualInflow,
        decimal ActualOutflow);

    public sealed record DashboardSyncSummaryItem(
        int RecentRunCount,
        string? LatestRunStatus,
        long TotalRecordsWritten,
        long TotalRecordsFailed);

    public sealed record DashboardPeopleSummaryItem(
        int TotalEmployees,
        int ActiveEmployees);

    public sealed record DashboardEducationSummaryItem(
        int? CoursesCount,
        int? QuestionsCount,
        int? CustomersCount,
        DashboardCscaClassesSummaryItem? Classes);

    public sealed record DashboardCscaClassesSummaryItem(
        int TotalClasses,
        int TotalStudents,
        decimal TotalDebtAmount,
        IReadOnlyList<DashboardRankPointItem>? TopClassesByStudents,
        IReadOnlyList<DashboardMixPointItem>? StudentsByCourse);

    public sealed record DashboardFashionSummaryItem(
        int? ProductsCount,
        int? OrdersCount,
        DashboardFashionInventorySummaryItem? Inventory);

    public sealed record DashboardFashionInventorySummaryItem(
        int ActiveSkuCount,
        int TotalOnHandStock,
        int OutOfStockSkuCount,
        IReadOnlyList<DashboardRankPointItem>? TopSkusByStock,
        IReadOnlyList<DashboardMixPointItem>? StockByProduct);

    public sealed record DashboardRankPointItem(string Label, int Count);

    public sealed record DashboardMixPointItem(string Label, int Count);

    /// <summary>
    /// Fetches consolidated dashboard metrics in a single aggregated API call.
    /// Returns null when the server does not yet support this endpoint (e.g. 404 or legacy stub)
    /// so the caller can fall back gracefully to legacy endpoints.
    /// </summary>
    public async Task<DashboardSummaryItem?> GetDashboardSummaryAsync(
        string scope,
        int year,
        CancellationToken ct = default)
    {
        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? "company" : scope.Trim().ToLowerInvariant();
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/dashboard/summary?scope={Uri.EscapeDataString(normalizedScope)}&year={year}");

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                ClearLastApiError();
            return null;
        }

        try
        {
            var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummaryItem>>(_jsonOptions, ct);
            if (envelope?.Success != true || envelope.Data is null || string.IsNullOrWhiteSpace(envelope.Data.Scope))
                return null;

            return envelope.Data;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
