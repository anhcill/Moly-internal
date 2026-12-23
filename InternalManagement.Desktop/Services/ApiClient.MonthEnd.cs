using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record ClosingPnl(decimal Revenue, decimal CostOfGoodsSold, decimal GrossProfit,
        decimal OperatingExpenses, decimal NetProfit, decimal NetMarginPercent);
    public sealed record ClosingIssue(string Code, string Label, Guid SourceId, string Title, string Detail, decimal? Amount);
    public sealed record CostTarget(string CostCenter, Guid? TargetId, string Label);
    public sealed record SalaryLine(Guid PayslipId, Guid EmployeeId, string Name, decimal Amount,
        string CostCenter, Guid? TargetId, string Target);
    public sealed record Disbursement(Guid PeriodId, string PeriodName, DateTime PaidAt,
        Guid TransactionId, Guid DocumentId, decimal Amount, IReadOnlyList<SalaryLine> Lines);
    public sealed record MonthChange(Guid JournalId, string EntryNumber, DateTime EntryDate, decimal Amount, string Description)
    {
        public string PostingDay => EntryDate.AddHours(7).ToString("dd/MM/yyyy");
    }
    public sealed record MonthReport(int Year, int Month, bool Locked, DateTime? ClosedAt, string? ClosedBy,
        string Revision, ClosingPnl Pnl, IReadOnlyList<ClosingIssue> Issues, IReadOnlyList<Disbursement> Disbursements,
        bool CanClose, bool CanAdjust, IReadOnlyList<CostTarget> Targets, decimal PayrollToRecognize,
        IReadOnlyList<MonthChange> Adjustments);

    public async Task<T> MonthEndAsync<T>(DateTime month, string action, object? body, CancellationToken ct)
        where T : class
    {
        var url = $"api/v1/finance/month-end/{month.Year}/{month.Month}{action}";
        using var response = await SendWithRefreshAsync(() => body == null ? _httpClient.GetAsync(url, ct)
            : _httpClient.PostAsJsonAsync(url, body, _jsonOptions, ct), ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<ApiEnvelope<T>>(_jsonOptions, ct);
        return result is { Success: true, Data: { } data } ? data
            : throw new InvalidOperationException("Không tải được dữ liệu đóng kỳ.");
    }
}
