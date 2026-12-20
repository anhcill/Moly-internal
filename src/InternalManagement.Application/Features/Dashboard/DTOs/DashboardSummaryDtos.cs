using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Integration.DTOs;

namespace InternalManagement.Application.Features.Dashboard.DTOs;

public sealed record DashboardSummaryDto(
    string Scope,
    int Year,
    DateTime GeneratedAtUtc,
    CompanyFinancialOverviewDto? FinanceOverview,
    IReadOnlyList<DashboardMonthlyCashFlowDto> MonthlyCashFlow,
    DashboardSyncSummaryDto? Sync,
    PaginatedResult<DeadLetterDto>? DeadLetters,
    DashboardPeopleSummaryDto? People,
    AttendanceSummaryDto? Attendance,
    DashboardEducationSummaryDto? Education,
    DashboardFashionSummaryDto? Fashion);

public sealed record DashboardMonthlyCashFlowDto(
    int MonthNumber,
    decimal ActualInflow,
    decimal ActualOutflow);

public sealed record DashboardSyncSummaryDto(
    int RecentRunCount,
    string? LatestRunStatus,
    long TotalRecordsWritten,
    long TotalRecordsFailed);

public sealed record DashboardPeopleSummaryDto(
    int TotalEmployees,
    int ActiveEmployees);

public sealed record DashboardEducationSummaryDto(
    int? CoursesCount,
    int? QuestionsCount,
    int? CustomersCount,
    DashboardCscaClassesSummaryDto? Classes);

public sealed record DashboardCscaClassesSummaryDto(
    int TotalClasses,
    int TotalStudents,
    decimal TotalDebtAmount,
    IReadOnlyList<DashboardRankPointDto> TopClassesByStudents,
    IReadOnlyList<DashboardMixPointDto> StudentsByCourse);

public sealed record DashboardFashionSummaryDto(
    int? ProductsCount,
    int? OrdersCount,
    DashboardFashionInventorySummaryDto? Inventory);

public sealed record DashboardFashionInventorySummaryDto(
    int ActiveSkuCount,
    int TotalOnHandStock,
    int OutOfStockSkuCount,
    IReadOnlyList<DashboardRankPointDto> TopSkusByStock,
    IReadOnlyList<DashboardMixPointDto> StockByProduct);

public sealed record DashboardRankPointDto(string Label, int Count);

public sealed record DashboardMixPointDto(string Label, int Count);
