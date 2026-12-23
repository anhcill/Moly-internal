using System.Globalization;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.ViewModels;

public sealed class DashboardViewModel : ObservableViewModel
{
    public const string CompanyScope = "company";
    public const string EducationScope = "education";
    public const string FashionScope = "fashion";

    private readonly ApiClient _apiClient;
    public bool CanForecast => _apiClient.CurrentSession?.User.Permissions?.Contains(
        "Permissions.FinanceReports.View", StringComparer.OrdinalIgnoreCase) == true;
    public Task<ApiClient.CashForecast> ForecastAsync(decimal threshold, decimal? opening, DateOnly? payday, CancellationToken ct)
        => _apiClient.GetForecastAsync(Scope, threshold, opening, payday, ct);
    private IReadOnlyList<TodaySection> _today = [];
    private string _todayStatus = "Đang tải…";
    private readonly Dictionary<string, DateTime> _lastTodayUpdate = [];
    public IReadOnlyList<TodaySection> Today { get => _today; private set => Set(ref _today, value); }
    public string TodayStatus { get => _todayStatus; private set => Set(ref _todayStatus, value); }
    private string _coursesCount = "—";
    private string _questionsCount = "—";
    private string _customersCount = "—";
    private string _syncHealthSummary = "Đang kiểm tra...";
    private string _deadLetterSummary = "Dead-Letters: đang kiểm tra...";
    private bool _isApiHealthy;
    private string _scope = CompanyScope;
    private string _scopeTitle = "Toàn công ty";
    private string _scopeDescription = "Bức tranh hợp nhất Công nghệ - Giáo dục và Thời trang";
    private string _updatedAt = "Đang tải dữ liệu...";
    private string _financeNote = "Dữ liệu tài chính từ đầu năm đến hiện tại";
    private string _peopleSummary = "Đang tổng hợp nhân sự";
    private string _attendanceSummary = "Đang tổng hợp chấm công";
    private IReadOnlyList<DashboardKpiItem> _kpis = [];
    private IReadOnlyList<DashboardFinanceBarItem> _financeBars = [];
    private IReadOnlyList<DashboardRank> _ranks = [];
    private IReadOnlyList<DashboardAlertItem> _alerts = [];

    public DashboardViewModel(ApiClient apiClient) => _apiClient = apiClient;

    public string CoursesCount { get => _coursesCount; set => Set(ref _coursesCount, value); }
    public string QuestionsCount { get => _questionsCount; set => Set(ref _questionsCount, value); }
    public string CustomersCount { get => _customersCount; set => Set(ref _customersCount, value); }
    public string SyncHealthSummary { get => _syncHealthSummary; private set => Set(ref _syncHealthSummary, value); }
    public string DeadLetterSummary { get => _deadLetterSummary; private set => Set(ref _deadLetterSummary, value); }
    public bool IsApiHealthy { get => _isApiHealthy; private set => Set(ref _isApiHealthy, value); }
    public string Scope { get => _scope; private set => Set(ref _scope, value); }
    public string ScopeTitle { get => _scopeTitle; private set => Set(ref _scopeTitle, value); }
    public string ScopeDescription { get => _scopeDescription; private set => Set(ref _scopeDescription, value); }
    public string UpdatedAt { get => _updatedAt; private set => Set(ref _updatedAt, value); }
    public string FinanceNote { get => _financeNote; private set => Set(ref _financeNote, value); }
    public string PeopleSummary { get => _peopleSummary; private set => Set(ref _peopleSummary, value); }
    public string AttendanceSummary { get => _attendanceSummary; private set => Set(ref _attendanceSummary, value); }
    public IReadOnlyList<DashboardKpiItem> Kpis { get => _kpis; private set => Set(ref _kpis, value); }
    public IReadOnlyList<DashboardFinanceBarItem> FinanceBars { get => _financeBars; private set => Set(ref _financeBars, value); }
    public IReadOnlyList<DashboardRank> Ranks { get => _ranks; private set => Set(ref _ranks, value); }
    public string RankTitle { get; private set; } = "";
    public IReadOnlyList<DashboardSlice> Slices { get; private set; } = [];
    public string MixTitle { get; private set; } = "";
    public string MixTotal { get; private set; } = "";
    public string MixUnit { get; private set; } = "";
    public System.Windows.Media.PointCollection NetLine { get; private set; } = new();
    public double ZeroY { get; private set; }
    public string NetCaption { get; private set; } = "";
    public string TrendSummary { get; private set; } = "";
    public string CashSummary { get; private set; } = "";
    public string SyncSummary { get; private set; } = "";
    public string ActivitySummary { get; private set; } = "";
    public IReadOnlyList<DashboardMonth> Months { get; private set; } = [];
    public ApiClient.PaginatedData<ApiClient.DeadLetterItem>? Queue { get; private set; }
    public Task<ApiClient.PaginatedData<ApiClient.DeadLetterItem>?> LoadQueuePageAsync(int page, CancellationToken ct)
        => _apiClient.GetDeadLettersAsync(false, page, ct);
    private int _selectedYear = DateTime.Today.Year;
    private string _cashFlowSubtitle = $"Toàn công ty · Đủ 12 tháng năm {DateTime.Today.Year}";
    private int _generation;
    public IReadOnlyList<DashboardAlertItem> Alerts { get => _alerts; private set => Set(ref _alerts, value); }
    public int SelectedYear
    {
        get => _selectedYear;
        set
        {
            var clamped = Math.Clamp(value, 2020, DateTime.Today.Year + 2);
            if (_selectedYear == clamped) return;
            Set(ref _selectedYear, clamped);
            CashFlowSubtitle = $"Toàn công ty · Đủ 12 tháng năm {_selectedYear} (tự chuyển năm mới)";
        }
    }
    public string CashFlowSubtitle { get => _cashFlowSubtitle; private set => Set(ref _cashFlowSubtitle, value); }

    public async Task RefreshAsync(string scope = CompanyScope, CancellationToken ct = default)
    {
        var generation = ++_generation;
        Scope = NormalizeScope(scope);
        OnPropertyChanged(nameof(CanForecast));
        Today = [];
        TodayStatus = "Đang cập nhật…";
        ApplyScopeCopy();
        UpdatedAt = "Đang cập nhật báo cáo...";

        var businessSegment = Scope switch
        {
            EducationScope => "TECHNOLOGY_EDUCATION",
            FashionScope => "FASHION",
            _ => null
        };
        // Tự động chuyển sang năm mới khi bước qua ngày 01/01 năm kế tiếp nếu đang ở năm trước đó chưa chọn thủ công
        if (_selectedYear < 2020) _selectedYear = DateTime.Today.Year;
        CashFlowSubtitle = $"Toàn công ty · Đủ 12 tháng năm {_selectedYear} (tự chuyển năm mới)";

        var includeEducation = Scope is CompanyScope or EducationScope;
        var includeFashion = Scope is CompanyScope or FashionScope;

        // Fast path: single aggregated SQL summary request (replaces 14+ heavy paginated endpoints)
        var requestedScope = Scope;
        var todayTask = SafeAsync(() => _apiClient.GetTodayAsync(requestedScope, ct));
        var summary = await SafeAsync(() => _apiClient.GetDashboardSummaryAsync(requestedScope, _selectedYear, ct));
        var today = await todayTask;
        ct.ThrowIfCancellationRequested();
        if (generation != _generation) return;

        if (today is not null && !_apiClient.RequiresAuthentication)
        {
            var local = today.GeneratedAtUtc.AddHours(7);
            _lastTodayUpdate[Scope] = local;
            Today = TodayCard.BuildSections(today);
            TodayStatus = Today.Count == 0 ? "Không có mục phù hợp với quyền hiện tại."
                : $"{local:dd/MM/yyyy · HH:mm}  ·  Giờ Việt Nam";
        }
        else
        {
            TodayStatus = _lastTodayUpdate.TryGetValue(Scope, out var last)
                ? $"Chưa tải được · Cập nhật gần nhất {last:HH:mm dd/MM/yyyy}"
                : "Chưa tải được dữ liệu hôm nay. Bấm Làm mới để thử lại.";
        }

        if (summary is not null)
        {
            ApplyAggregatedSummary(summary, includeEducation, includeFashion);
            return;
        }

        if (_apiClient.RequiresAuthentication) return;

        // Graceful fallback for older servers or legacy unit test stubs
        await RefreshLegacyAsync(generation, businessSegment, includeEducation, includeFashion, ct);
    }

    public void RefreshReminders(ApiClient.TodaySnapshot snapshot)
    {
        if (ReferenceEquals(Today.FirstOrDefault()?.Cards.FirstOrDefault()?.Snapshot, snapshot))
            Today = TodayCard.BuildSections(snapshot);
    }

    private void ApplyAggregatedSummary(
        ApiClient.DashboardSummaryItem summary,
        bool includeEducation,
        bool includeFashion)
    {
        var monthTotals = new Dictionary<int, (decimal Inflow, decimal Outflow)>();
        if (summary.MonthlyCashFlow is not null)
        {
            foreach (var row in summary.MonthlyCashFlow)
            {
                if (row.MonthNumber is >= 1 and <= 12)
                {
                    monthTotals[row.MonthNumber] = (Math.Max(0m, row.ActualInflow), Math.Max(0m, row.ActualOutflow));
                }
            }
        }

        var classes = summary.Education?.Classes;
        var inventory = summary.Fashion?.Inventory;

        var topSkus = inventory?.TopSkusByStock ?? Array.Empty<ApiClient.DashboardRankPointItem>();
        var topClasses = classes?.TopClassesByStudents ?? Array.Empty<ApiClient.DashboardRankPointItem>();
        var topItems = (Scope == FashionScope
            ? topSkus.Select(x => (Label: x.Label, Count: x.Count))
            : topClasses.Select(x => (Label: x.Label, Count: x.Count)))
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToArray();

        var stockMix = inventory?.StockByProduct ?? Array.Empty<ApiClient.DashboardMixPointItem>();
        var courseMix = classes?.StudentsByCourse ?? Array.Empty<ApiClient.DashboardMixPointItem>();
        var mixItems = Scope == FashionScope
            ? stockMix.Select(x => (Label: x.Label, Count: x.Count))
            : courseMix.Select(x => (Label: x.Label, Count: x.Count));

        ApplyResolvedMetrics(
            isApiHealthy: true,
            includeEducation: includeEducation,
            includeFashion: includeFashion,
            finance: summary.FinanceOverview,
            monthTotals: monthTotals,
            hasSyncData: summary.Sync is not null,
            syncRunCount: summary.Sync?.RecentRunCount ?? 0,
            latestSyncStatus: FormatSyncStatusLabel(summary.Sync?.LatestRunStatus),
            syncWritten: summary.Sync?.TotalRecordsWritten ?? 0,
            syncFailed: summary.Sync?.TotalRecordsFailed ?? 0,
            deadLetters: summary.DeadLetters,
            totalEmployees: summary.People?.TotalEmployees,
            activeEmployees: summary.People?.ActiveEmployees,
            attendance: summary.Attendance,
            coursesCount: summary.Education?.CoursesCount,
            questionsCount: summary.Education?.QuestionsCount,
            customersCount: summary.Education?.CustomersCount,
            classCount: classes?.TotalClasses,
            studentsCount: classes?.TotalStudents ?? 0,
            educationDebt: classes?.TotalDebtAmount ?? 0m,
            productsCount: summary.Fashion?.ProductsCount,
            ordersCount: summary.Fashion?.OrdersCount,
            hasInventoryData: inventory is not null,
            activeSkuCount: inventory?.ActiveSkuCount ?? 0,
            totalStock: inventory?.TotalOnHandStock ?? 0,
            outOfStockSkuCount: inventory?.OutOfStockSkuCount ?? 0,
            topRanks: topItems,
            mixSource: mixItems);
    }

    private async Task RefreshLegacyAsync(
        int generation,
        string? businessSegment,
        bool includeEducation,
        bool includeFashion,
        CancellationToken ct)
    {
        var yearStart = new DateTime(_selectedYear, 1, 1);
        var yearEndExclusive = _selectedYear == DateTime.Today.Year
            ? DateTime.Today.AddDays(1)
            : new DateTime(_selectedYear + 1, 1, 1);
        var monthStart = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var monthEnd = DateOnly.FromDateTime(DateTime.Today);

        var healthTask = _apiClient.CheckHealthAsync(ct);
        var financeTask = SafeAsync(() => _apiClient.GetCompanyFinancialOverviewAsync(yearStart, yearEndExclusive, ct));
        var trendTask = SafeAsync(() => _apiClient.GetFinanceWorkspaceAsync(yearStart, 12, ct: ct));
        var syncRunsTask = SafeAsync(() => _apiClient.GetSyncRunsAsync(ct));
        var deadLettersTask = SafeAsync(() => _apiClient.GetDeadLettersAsync(resolved: false, ct: ct));
        var employeesTask = SafeAsync(() => _apiClient.GetEmployeesAsync(businessSegment: businessSegment, ct: ct));
        var attendanceTask = SafeAsync(() => _apiClient.GetAttendanceSummaryAsync(monthStart, monthEnd, businessSegment: businessSegment, ct: ct));

        var coursesTask = includeEducation ? SafeAsync(() => _apiClient.GetCoursesAsync(ct: ct)) : NullTask<ApiClient.PaginatedData<ApiClient.CourseItem>>();
        var questionsTask = includeEducation ? SafeAsync(() => _apiClient.GetQuestionsAsync(ct: ct)) : NullTask<ApiClient.PaginatedData<ApiClient.QuestionItem>>();
        var customersTask = includeEducation ? SafeAsync(() => _apiClient.GetCustomersAsync(ct: ct)) : NullTask<ApiClient.PaginatedData<ApiClient.CustomerItem>>();
        var classesTask = includeEducation ? SafeAsync(() => _apiClient.GetAllCscaClassesAsync(ct)) : NullTask<IReadOnlyList<ApiClient.CscaClassItem>>();
        var productsTask = includeFashion ? SafeAsync(() => _apiClient.GetFashionProductsAsync(ct: ct)) : NullTask<ApiClient.PaginatedData<ApiClient.FashionProductItem>>();
        var variantsTask = includeFashion ? SafeAsync(() => _apiClient.GetActiveSellableFashionVariantsAsync(ct)) : NullTask<IReadOnlyList<ApiClient.FashionVariantItem>>();
        var ordersTask = includeFashion ? SafeAsync(() => _apiClient.GetSalesOrdersAsync(ct: ct)) : NullTask<ApiClient.PaginatedData<ApiClient.SalesOrderSummaryItem>>();

        await Task.WhenAll(
            healthTask, financeTask, trendTask, syncRunsTask, deadLettersTask, employeesTask, attendanceTask,
            coursesTask, questionsTask, customersTask, classesTask, productsTask, variantsTask, ordersTask);

        ct.ThrowIfCancellationRequested();
        if (generation != _generation) return;

        var finance = await financeTask;
        var syncRuns = await syncRunsTask;
        var deadLetters = await deadLettersTask;
        var employees = await employeesTask;
        var attendance = await attendanceTask;
        var courses = await coursesTask;
        var questions = await questionsTask;
        var customers = await customersTask;
        var classData = await classesTask;
        var classes = classData ?? [];
        var products = await productsTask;
        var variantData = await variantsTask;
        var variants = variantData ?? [];
        var orders = await ordersTask;

        var active = employees?.Items.Count(x => string.Equals(x.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase));
        if (employees is not null && employees.TotalCount > employees.Items.Count)
        {
            active = (await SafeAsync(() => _apiClient.GetEmployeesAsync(status: "ACTIVE", businessSegment: businessSegment, ct: ct, pageSize: 1)))?.TotalCount;
            if (generation != _generation) return;
        }

        var apiMonths = (await trendTask)?.Months ?? [];
        var monthTotals = new Dictionary<int, (decimal Inflow, decimal Outflow)>();
        foreach (var row in apiMonths)
        {
            // Normalize UTC timestamps (e.g. 2025-12-31T17:00:00Z -> 2026-01-01 VN) to avoid duplicate month buckets
            var localMonth = row.Month.Kind == DateTimeKind.Utc ? row.Month.AddHours(7) : row.Month;
            if (localMonth.Year != _selectedYear) continue;
            if (string.Equals(row.Kind, "Forecast", StringComparison.OrdinalIgnoreCase)) continue;

            var current = monthTotals.GetValueOrDefault(localMonth.Month);
            monthTotals[localMonth.Month] = (
                current.Inflow + Math.Max(0m, row.ActualInflow),
                current.Outflow + Math.Max(0m, row.ActualOutflow));
        }

        var runs = syncRuns?.Items ?? [];
        var top = (Scope == FashionScope
            ? variants.Select(x => (Label: x.Sku, Count: x.OnHandQuantity))
            : classes.Select(x => (Label: x.Name, Count: x.StudentCount)))
            .OrderByDescending(x => x.Count).Take(5).ToArray();
        var mix = Scope == FashionScope
            ? variants.GroupBy(x => x.ProductName).Select(g => (g.Key, g.Sum(x => Math.Max(0, x.OnHandQuantity))))
            : classes.GroupBy(x => x.CourseTitle).Select(g => (g.Key, g.Sum(x => Math.Max(0, x.StudentCount))));

        ApplyResolvedMetrics(
            isApiHealthy: (await healthTask).IsHealthy,
            includeEducation: includeEducation,
            includeFashion: includeFashion,
            finance: finance,
            monthTotals: monthTotals,
            hasSyncData: syncRuns is not null,
            syncRunCount: runs.Count,
            latestSyncStatus: runs.Count > 0 ? runs[0].StatusLabel : null,
            syncWritten: runs.Sum(x => (long)x.RecordsWritten),
            syncFailed: runs.Sum(x => (long)x.RecordsFailed),
            deadLetters: deadLetters,
            totalEmployees: employees?.TotalCount,
            activeEmployees: active,
            attendance: attendance,
            coursesCount: courses?.TotalCount,
            questionsCount: questions?.TotalCount,
            customersCount: customers?.TotalCount,
            classCount: classData?.Count,
            studentsCount: classes.Sum(x => x.StudentCount),
            educationDebt: classes.Sum(x => x.DebtAmount),
            productsCount: products?.TotalCount,
            ordersCount: orders?.TotalCount,
            hasInventoryData: variantData is not null,
            activeSkuCount: variants.Count,
            totalStock: variants.Sum(x => Math.Max(0, x.OnHandQuantity)),
            outOfStockSkuCount: variants.Count(x => x.OnHandQuantity <= 0),
            topRanks: top,
            mixSource: mix);
    }

    private void ApplyResolvedMetrics(
        bool isApiHealthy,
        bool includeEducation,
        bool includeFashion,
        ApiClient.CompanyFinancialOverviewItem? finance,
        Dictionary<int, (decimal Inflow, decimal Outflow)> monthTotals,
        bool hasSyncData,
        int syncRunCount,
        string? latestSyncStatus,
        long syncWritten,
        long syncFailed,
        ApiClient.PaginatedData<ApiClient.DeadLetterItem>? deadLetters,
        int? totalEmployees,
        int? activeEmployees,
        ApiClient.AttendanceSummaryItem? attendance,
        int? coursesCount,
        int? questionsCount,
        int? customersCount,
        int? classCount,
        int studentsCount,
        decimal educationDebt,
        int? productsCount,
        int? ordersCount,
        bool hasInventoryData,
        int activeSkuCount,
        int totalStock,
        int outOfStockSkuCount,
        (string Label, int Count)[] topRanks,
        IEnumerable<(string Label, int Count)> mixSource)
    {
        CoursesCount = coursesCount?.ToString(CultureInfo.InvariantCulture) ?? "—";
        QuestionsCount = questionsCount?.ToString(CultureInfo.InvariantCulture) ?? "—";
        CustomersCount = customersCount?.ToString(CultureInfo.InvariantCulture) ?? "—";
        IsApiHealthy = isApiHealthy;
        Queue = deadLetters;
        SyncHealthSummary = !hasSyncData ? "Chưa có dữ liệu" : (syncRunCount > 0 ? (latestSyncStatus ?? "Chưa có lần chạy") : "Chưa có lần chạy");
        SyncSummary = syncRunCount == 0 ? SyncHealthSummary :
            $"{syncRunCount} lần gần nhất · {syncWritten:N0} đã ghi · {syncFailed:N0} lỗi";
        DeadLetterSummary = deadLetters is null ? "Chưa tải được hàng đợi" : $"{deadLetters.TotalCount:N0} bản ghi chờ xử lý";
        var selected = ResolveFinanceScope(finance, Scope);
        PeopleSummary = activeEmployees is null ? "Chưa có dữ liệu nhân sự" : $"{activeEmployees:N0}/{totalEmployees:N0} đang làm việc";
        AttendanceSummary = attendance is not { TotalRecords: > 0 } ? "Chưa có dữ liệu chấm công tháng này"
            : $"{attendance.PresentCount:N0} đúng giờ · {attendance.LateCount:N0} muộn · {attendance.AbsentCount:N0} vắng";
        FinanceNote = $"01/01 – {DateTime.Today:dd/MM/yyyy} · {selected?.ProfitDataStatusName ?? "Chưa có dữ liệu"}";
        CashSummary = selected is null ? "Chưa có dữ liệu dòng tiền" :
            $"Chi {CompactMoney(selected.TotalExpense)}   ·   Dòng tiền ròng {CompactMoney(selected.NetCashFlow)}   ·   {selected.CashTransactionCount:N0} giao dịch";
        ActivitySummary = Scope == FashionScope
            ? !hasInventoryData ? "Chưa tải được tồn kho" : $"{activeSkuCount:N0} SKU đang bán · {totalStock:N0} đơn vị trong kho"
            : $"{CoursesCount} khóa học · {CustomersCount} khách hàng · {QuestionsCount} câu hỏi";
        RankTitle = Scope == FashionScope ? "Tồn kho theo SKU" : "Sĩ số lớp CSCA";
        var peak = Math.Max(1, topRanks.FirstOrDefault().Count);
        Ranks = topRanks.Select(x => new DashboardRank(x.Label, x.Count, Math.Max(0, x.Count) * 100d / peak)).ToArray();
        var inventory = Scope == FashionScope;
        MixTitle = inventory ? "Cơ cấu tồn kho" : "Cơ cấu học viên theo khóa";
        MixUnit = inventory ? "đơn vị" : "lượt học";
        Slices = BuildSlices(mixSource);
        MixTotal = (inventory ? !hasInventoryData : !classCount.HasValue)
            ? "—"
            : Slices.Sum(x => x.Count).ToString("N0", CultureInfo.CurrentCulture);

        var fullYear = Enumerable.Range(1, 12)
            .Select(m =>
            {
                var totals = monthTotals.GetValueOrDefault(m);
                return (MonthNumber: m, Inflow: totals.Inflow, Outflow: totals.Outflow);
            })
            .ToArray();

        var max = Math.Max(1m, fullYear.Select(x => Math.Max(x.Inflow, x.Outflow)).DefaultIfEmpty().Max());
        var totalYearInflow = fullYear.Sum(x => x.Inflow);
        var totalYearOutflow = fullYear.Sum(x => x.Outflow);
        var focusMonth = _selectedYear == DateTime.Today.Year ? DateTime.Today.Month : 12;
        var focusRow = fullYear[focusMonth - 1];

        TrendSummary = $"Năm {_selectedYear} · Tổng Thu {CompactMoney(totalYearInflow)} · Tổng Chi {CompactMoney(totalYearOutflow)}  |  T{focusMonth}/{_selectedYear}: Thu {CompactMoney(focusRow.Inflow)} · Chi {CompactMoney(focusRow.Outflow)}";
        Months = fullYear.Select(x => new DashboardMonth(
            $"T{x.MonthNumber}",
            (double)(x.Inflow / max * 105m),
            (double)(x.Outflow / max * 105m),
            $"Tháng {x.MonthNumber:00}/{_selectedYear} · Thu {x.Inflow:N0} đ · Chi {x.Outflow:N0} đ · Ròng {x.Inflow - x.Outflow:N0} đ")).ToArray();

        var net = fullYear.Select(x => x.Inflow - x.Outflow).ToArray();
        var low = net.Prepend(0m).Min();
        var high = net.Prepend(0m).Max();
        var span = Math.Max(1m, high - low);
        double Y(decimal n) => 8 + (double)((high - n) / span * 80);
        ZeroY = Y(0);
        NetLine = new System.Windows.Media.PointCollection(net.Select((n, i) =>
            new System.Windows.Point(300d * (i + 0.5) / net.Length, Y(n))));
        NetLine.Freeze();
        NetCaption = $"Ròng cả năm {_selectedYear}  ·  {CompactMoney(totalYearInflow - totalYearOutflow)}";
        foreach (var property in new[] { nameof(Slices), nameof(MixTitle), nameof(MixTotal), nameof(MixUnit),
            nameof(NetLine), nameof(ZeroY), nameof(NetCaption), nameof(Months), nameof(TrendSummary), nameof(RankTitle), nameof(ActivitySummary), nameof(CashSummary), nameof(SyncSummary) })
            OnPropertyChanged(property);

        var kpis = new List<DashboardKpiItem>
        {
            new("Thực thu từ đầu năm", Money(selected?.TotalIncome), selected is null ? "Chưa có dữ liệu" : $"{selected.CashTransactionCount:N0} giao dịch", "Finance", "#14B8A6"),
            new("Lợi nhuận hoạt động", Money(selected?.OperatingProfit), selected is { TotalIncome: > 0 } ?
                $"Biên lợi nhuận {selected.OperatingProfit / selected.TotalIncome:P1}" : "Chưa có tỷ suất", "Finance", "#619CF9"),
            new("Nhân sự đang làm việc", Count(activeEmployees), totalEmployees is null ? "Chưa có dữ liệu" : $"Tổng {totalEmployees.Value:N0} hồ sơ", "People", "#A78BFA")
        };
        if (includeEducation)
            kpis.Add(new("Lớp CSCA", Count(classCount), !classCount.HasValue ? "Chưa có dữ liệu" : $"{studentsCount:N0} lượt học viên", "Classes", "#38BDF8"));
        if (Scope == EducationScope)
            kpis.Add(new("Công nợ học phí", Money(!classCount.HasValue ? null : educationDebt), "Tài chính lớp học", "Debt", "#F59E0B"));
        if (includeFashion)
            kpis.Add(new("Sản phẩm", Count(productsCount), !hasInventoryData ? "Chưa có tồn kho" : $"{totalStock:N0} đơn vị tồn kho", "Products", "#EC4899"));
        if (Scope == FashionScope)
            kpis.Add(new("Đơn hàng", Count(ordersCount), "Tất cả trạng thái", "Orders", "#F59E0B"));
        kpis.Add(new("Lỗi đồng bộ toàn công ty", Count(deadLetters?.TotalCount), deadLetters is null ? "Chưa tải được" : "Xem hàng đợi",
            "Queue", deadLetters?.TotalCount > 0 ? "#F87171" : "#14B8A6"));
        Kpis = kpis;
        FinanceBars = BuildFinanceBars(finance, Scope);
        Alerts = BuildAlerts(finance, attendance, educationDebt, outOfStockSkuCount, deadLetters?.TotalCount, IsApiHealthy);
        if (deadLetters?.Items.Count > 0)
        {
            var issue = deadLetters.Items.GroupBy(x => SyncIssue.Describe(x).Title).OrderByDescending(g => g.Count()).First();
            var sample = deadLetters.TotalCount > deadLetters.Items.Count ? " trên trang đầu" : "";
            Alerts = Alerts.Select(x => x.Target == "Queue" ? x with
                { Detail = $"{issue.Key} ({issue.Count()}{sample}) · Xem {deadLetters.TotalCount} bản ghi và hướng dẫn" } : x).ToArray();
        }
        UpdatedAt = $"Cập nhật {DateTime.Now:HH:mm · dd/MM/yyyy}";
    }

    private static string? FormatSyncStatusLabel(string? status) => status switch
    {
        null or "" => null,
        "Success" => "Thành công",
        "Failed" => "Thất bại",
        "Running" => "Đang chạy",
        "Partial" => "Một phần",
        _ => status
    };

    private static DashboardSlice[] BuildSlices(IEnumerable<(string Label, int Count)> values)
    {
        var ordered = values.Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToList();
        if (ordered.Count > 4)
            ordered = ordered.Take(3).Append(("Khác", ordered.Skip(3).Sum(x => x.Count))).ToList();
        var total = ordered.Sum(x => x.Count);
        var colors = new[] { "#818CF8", "#14B8A6", "#F59E0B", "#EC4899" };
        var start = 0d;
        return ordered.Select((item, i) =>
        {
            double fraction = (double)item.Count / total;
            var arc = new System.Windows.Media.DoubleCollection { fraction * Math.PI * (124 - 14) / 14, 100 };
            arc.Freeze();
            var slice = new DashboardSlice(string.IsNullOrWhiteSpace(item.Label) ? "Chưa phân loại" : item.Label,
                item.Count, $"{item.Count:N0}  ·  {fraction:P1}", colors[i], arc, start * 360 - 90);
            start += fraction;
            return slice;
        }).ToArray();
    }

    private static string Money(decimal? value) => value.HasValue ? CompactMoney(value.Value) : "—";
    private static string Count(int? value) => value?.ToString("N0", CultureInfo.CurrentCulture) ?? "—";

    private static DashboardFinanceBarItem[] BuildFinanceBars(ApiClient.CompanyFinancialOverviewItem? finance, string scope)
    {
        var areas = finance?.Areas ?? [];
        var max = areas.SelectMany(x => new[] { x.TotalIncome, x.TotalExpense }).DefaultIfEmpty(1m).Max();
        if (max <= 0) max = 1;
        return areas.Select(area => new DashboardFinanceBarItem(
            area.AreaName,
            CompactMoney(area.TotalIncome),
            CompactMoney(area.TotalExpense),
            CompactMoney(area.OperatingProfit),
            (double)(Math.Max(0m, area.TotalIncome) / max * 100m),
            (double)(Math.Max(0m, area.TotalExpense) / max * 100m),
            scope == CompanyScope || area.AreaCode.Equals(scope == EducationScope ? "TECHNOLOGY_EDUCATION" : "FASHION", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    private static List<DashboardAlertItem> BuildAlerts(
        ApiClient.CompanyFinancialOverviewItem? finance, ApiClient.AttendanceSummaryItem? attendance,
        decimal educationDebt, int outOfStockSkuCount, int? deadLetters, bool apiHealthy)
    {
        var dark = ThemeService.Instance.IsDark;
        string Bg(string lightHex, string darkHex) => dark ? darkHex : lightHex;
        string Fg(string lightHex, string darkHex) => dark ? darkHex : lightHex;

        var alerts = new List<DashboardAlertItem>();
        if (!apiHealthy) alerts.Add(new("API nội bộ đang gián đoạn", "Một số chỉ số có thể chưa cập nhật.", Fg("#DC2626", "#FCA5A5"), Bg("#FEF2F2", "#450A0A"), "Refresh"));
        if (deadLetters is null) alerts.Add(new("Chưa tải được hàng đợi", "Kiểm tra kết nối hoặc quyền xem bản ghi lỗi.", Fg("#B45309", "#FCD34D"), Bg("#FFFBEB", "#451A03"), "Refresh"));
        if (deadLetters > 0) alerts.Add(new("Lỗi đồng bộ toàn công ty", $"{deadLetters:N0} bản ghi chờ xử lý · Xem danh sách", Fg("#DC2626", "#FCA5A5"), Bg("#FEF2F2", "#450A0A"), "Queue"));
        if (finance?.HasUnclassifiedTransactions == true) alerts.Add(new("Giao dịch chưa phân loại", "Có dòng tiền chưa được gắn đúng mảng hoạt động.", Fg("#D97706", "#FCD34D"), Bg("#FFFBEB", "#451A03"), "Finance"));
        if (educationDebt > 0) alerts.Add(new("Công nợ học phí", $"Còn {CompactMoney(educationDebt)} cần theo dõi thu.", Fg("#D97706", "#FCD34D"), Bg("#FFFBEB", "#451A03"), "Debt"));
        if (outOfStockSkuCount > 0) alerts.Add(new("SKU hết hàng", $"{outOfStockSkuCount:N0} SKU đang có tồn kho bằng 0.", Fg("#C2410C", "#FDBA74"), Bg("#FFF7ED", "#431407"), "Stock"));
        if (attendance is { } summary && summary.LateCount + summary.AbsentCount > 0)
            alerts.Add(new("Chấm công tháng này", $"{summary.LateCount:N0} lượt đi muộn · {summary.AbsentCount:N0} lượt vắng.", Fg("#7C3AED", "#D8B4FE"), Bg("#F5F3FF", "#3B0764"), "Attendance"));
        if (alerts.Count == 0) alerts.Add(new("Vận hành ổn định", "Chưa phát hiện cảnh báo cần ưu tiên xử lý.", Fg("#059669", "#6EE7B7"), Bg("#ECFDF5", "#064E3B"), "Sync"));
        return alerts;
    }

    private static ApiClient.FinancialAreaSummaryItem? ResolveFinanceScope(ApiClient.CompanyFinancialOverviewItem? finance, string scope)
    {
        if (finance is null) return null;
        if (scope == CompanyScope) return finance.CompanyTotal;
        var code = scope == EducationScope ? "TECHNOLOGY_EDUCATION" : "FASHION";
        return finance.Areas?.FirstOrDefault(x => x.AreaCode.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyScopeCopy()
    {
        (ScopeTitle, ScopeDescription) = Scope switch
        {
            EducationScope => ("Công nghệ - Giáo dục", "Lớp học, học viên, công nợ, nhân sự và hiệu quả vận hành CSCA"),
            FashionScope => ("Thời trang", "Sản phẩm, tồn kho, đơn hàng, nhân sự và hiệu quả kinh doanh"),
            _ => ("Toàn công ty", "Bức tranh hợp nhất Công nghệ - Giáo dục và Thời trang")
        };
    }

    private static string NormalizeScope(string? scope) => scope?.Trim().ToLowerInvariant() switch
    {
        EducationScope => EducationScope,
        FashionScope => FashionScope,
        _ => CompanyScope
    };

    private static string CompactMoney(decimal value)
    {
        var absolute = Math.Abs(value);
        if (absolute >= 1_000_000_000m) return $"{value / 1_000_000_000m:N1} tỷ";
        if (absolute >= 1_000_000m) return $"{value / 1_000_000m:N1} triệu";
        if (absolute >= 1_000m) return $"{value / 1_000m:N0} nghìn";
        return $"{value:N0} đ";
    }

    private static async Task<T?> SafeAsync<T>(Func<Task<T?>> action) where T : class
    {
        try { return await action(); }
        catch { return null; }
    }

    private static Task<T?> NullTask<T>() where T : class => Task.FromResult<T?>(null);
}
public sealed record DashboardKpiItem(string Label, string Value, string Detail, string Target, string Accent);
public sealed record DashboardSlice(string Label, int Count, string Detail, string Color, System.Windows.Media.DoubleCollection Arc, double Angle);
public sealed record DashboardRank(string Label, int Count, double Percent);
public sealed record DashboardMonth(string Label, double IncomeHeight, double ExpenseHeight, string Detail);
public sealed record DashboardFinanceBarItem(string Label, string Income, string Expense, string Profit, double IncomePercent, double ExpensePercent, bool IsSelected);
public sealed record DashboardAlertItem(string Title, string Detail, string Foreground, string Background, string Target);
