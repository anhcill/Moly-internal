using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record ForecastItem(Guid Id, string Kind, string Title, string Detail,
        decimal Amount, DateOnly? DueDate, Guid? ClassId);
    public sealed record ForecastDay(DateOnly Date, decimal Income, decimal Expense,
        decimal? Conservative, decimal? Expected, IReadOnlyList<ForecastItem> Items);
    public sealed record CashForecast(string Scope, DateTime GeneratedAtUtc, decimal? OpeningBalance,
        bool ManualOpening, decimal Threshold, DateOnly? FirstBelow, DateOnly? ConservativeBelow,
        IReadOnlyList<ForecastDay> Days, IReadOnlyList<ForecastItem> Unscheduled, IReadOnlyList<string> Notices);

    public async Task<CashForecast> GetForecastAsync(string scope, decimal threshold,
        decimal? openingBalance, DateOnly? payrollDate, CancellationToken ct)
    {
        var body = new { scope, threshold, openingBalance, payrollDate };
        using var response = await SendWithRefreshAsync(
            () => _httpClient.PostAsJsonAsync("api/v1/dashboard/forecast", body, _jsonOptions, ct), ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<ApiEnvelope<CashForecast>>(_jsonOptions, ct);
        if (result is not { Success: true, Data: { Days.Count: 30 } data } || data.Scope != scope)
            throw new InvalidOperationException("Chưa tải được dự báo cho phạm vi này.");
        return data;
    }
}
