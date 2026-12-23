namespace InternalManagement.Application.Features.Dashboard.DTOs;

public sealed record CashForecastRequest(string Scope = "company", decimal Threshold = 0,
    decimal? OpeningBalance = null, DateOnly? PayrollDate = null);
public sealed record ForecastItem(Guid Id, string Kind, string Title, string Detail, decimal Amount,
    DateOnly? DueDate, Guid? ClassId = null);
public sealed record ForecastDay(DateOnly Date, decimal Income, decimal Expense,
    decimal? Conservative, decimal? Expected, IReadOnlyList<ForecastItem> Items);
public sealed record CashForecastDto(string Scope, DateTime GeneratedAtUtc, decimal? OpeningBalance,
    bool ManualOpening, decimal Threshold, DateOnly? FirstBelow, DateOnly? ConservativeBelow,
    IReadOnlyList<ForecastDay> Days, IReadOnlyList<ForecastItem> Unscheduled, IReadOnlyList<string> Notices);
