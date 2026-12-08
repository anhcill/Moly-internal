using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class CostBreakEvenView : UserControl
{
    private static readonly TimeSpan CscaBusinessUtcOffset = TimeSpan.FromHours(7);
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private bool _suppressFilterEvents;

    public sealed record BreakdownRow(string Label, string Detail, string AmountDisplay);

    public sealed record ClassOverviewRow(
        Guid ClassId,
        string ClassCode,
        string ClassName,
        decimal TuitionFee,
        int StudentCount,
        decimal ActualRevenue,
        decimal StaffExpense,
        decimal NetProfit,
        string Status)
    {
        public string TuitionFeeDisplay => TuitionFee > 0 ? $"{TuitionFee:N0} đ" : "Miễn phí";
        public string StudentCountDisplay => $"{StudentCount:N0} HV";
        public string ActualRevenueDisplay => $"{ActualRevenue:N0} đ";
        public string StaffExpenseDisplay => $"{StaffExpense:N0} đ";
        public string NetProfitDisplay => NetProfit >= 0 ? $"+{NetProfit:N0} đ" : $"{NetProfit:N0} đ";
        public string StatusBadge => NetProfit > 0 ? "✓ Đang có lãi" : ActualRevenue == 0 && StaffExpense == 0 ? "Chưa phát sinh" : "Chưa hòa vốn";
    }

    public CostBreakEvenView()
    {
        InitializeComponent();
        FromDatePicker.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        ToDatePicker.SelectedDate = DateTime.Today;
        UpdateDatePickerEnabledState();
    }

    public event RoutedEventHandler? RefreshRequested;
    public event RoutedEventHandler? FiltersChanged;

    public bool UseFullCourseScope => FullCourseScopeCheckBox?.IsChecked == true;
    public DateTime? FromDate => UseFullCourseScope && SelectedClassId.HasValue ? null : ToBusinessUtcBoundary(FromDatePicker?.SelectedDate?.Date);
    public DateTime? ToDateExclusive => UseFullCourseScope && SelectedClassId.HasValue ? null : ToBusinessUtcBoundary(ToDatePicker?.SelectedDate?.Date.AddDays(1));
    public Guid? SelectedClassId => ClassSelector?.SelectedValue is Guid id ? id : null;

    public void SetClassOptions(IEnumerable<ApiClient.CscaClassItem> classes)
    {
        _suppressFilterEvents = true;
        try
        {
            var selectedId = SelectedClassId;
            var list = classes.OrderBy(x => x.Name).ToList();
            ClassSelector.ItemsSource = list;
            ClassSelector.SelectedValue = selectedId;
            FilterScopeText.Text = selectedId.HasValue
                ? (ClassSelector.SelectedItem as ApiClient.CscaClassItem)?.Name ?? "Lớp đã chọn"
                : "Tất cả lớp học";
            UpdateDatePickerEnabledState();
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    public void SetOverviewClasses(IEnumerable<ApiClient.CscaClassItem> classes)
    {
        _suppressFilterEvents = true;
        try
        {
            var rows = classes
                .Where(c => !string.Equals(c.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.TotalRevenue)
                .ThenBy(c => c.Code)
                .Select(c => new ClassOverviewRow(
                    c.Id,
                    c.Code,
                    c.Name,
                    c.TuitionFee,
                    c.StudentCount,
                    c.TotalRevenue,
                    c.TotalStaffExpense,
                    c.TotalRevenue - c.TotalStaffExpense,
                    c.Status))
                .ToList();

            AllClassesBreakEvenGrid.ItemsSource = rows;
            var totalRev = rows.Sum(x => x.ActualRevenue);
            var totalExp = rows.Sum(x => x.StaffExpense);
            var totalNet = totalRev - totalExp;
            AllClassesSummaryText.Text = string.Format(
                Vi,
                "{0} lớp · Thực thu: {1:N0} đ · Chi phí GV đã dạy: {2:N0} đ · Chênh lệch hiện tại: {3}{4:N0} đ",
                rows.Count, totalRev, totalExp, totalNet >= 0 ? "+" : "", totalNet);

            if (SelectedClassId.HasValue)
            {
                var match = rows.FirstOrDefault(r => r.ClassId == SelectedClassId.Value);
                if (match is not null)
                    AllClassesBreakEvenGrid.SelectedItem = match;
            }
            else
            {
                AllClassesBreakEvenGrid.SelectedItem = null;
            }
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    public void BindBreakEvenDetail(ApiClient.CscaClassBreakEvenItem? breakEven, decimal allClassesRevenue, decimal allClassesTeacherCost)
    {
        if (breakEven is null)
        {
            ClassDetailSection.Visibility = Visibility.Collapsed;
            var netAll = allClassesRevenue - allClassesTeacherCost;
            RevenueMetricText.Text = string.Format(Vi, "{0:N0} đ", allClassesRevenue);
            RevenueSubText.Text = "Tổng thực thu tất cả lớp trong phạm vi";
            TeacherCostMetricText.Text = string.Format(Vi, "{0:N0} đ", allClassesTeacherCost);
            TeacherCostSubText.Text = "Tổng chi phí giáo viên đã phát sinh (LMS)";
            OtherCostMetricText.Text = "—";
            OtherCostSubText.Text = "Chọn 1 lớp để tách cố định / biến đổi";
            BreakEvenMetricText.Text = "Chọn 1 lớp";
            BreakEvenSubText.Text = "Nhấp vào 1 lớp ở bảng dưới để xem hòa vốn";
            NetProfitMetricText.Text = string.Format(Vi, "{0}{1:N0} đ", netAll >= 0 ? "+" : "", netAll);
            NetProfitMetricText.Foreground = netAll >= 0
                ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                : new SolidColorBrush(Color.FromRgb(239, 68, 68));
            NetProfitSubText.Text = "Thực thu trừ chi phí GV đã dạy";
            AnalysisNoteText.Text = "Chọn một lớp ở thanh lọc phía trên hoặc nhấp vào một lớp trong bảng bên dưới để xem bảng tính hòa vốn chi tiết (học phí, chi phí GV, số HV hòa vốn, lợi nhuận).";
            return;
        }

        ClassDetailSection.Visibility = Visibility.Visible;

        var listedTuition = breakEven.ListedTuitionFee > 0 ? breakEven.ListedTuitionFee : breakEven.AverageRevenuePerStudent;
        var uncollected = Math.Max(0m, breakEven.PotentialRevenue - breakEven.ActualRevenue);
        var otherCosts = breakEven.LedgerFixedCost + breakEven.LedgerVariableCost + breakEven.LedgerUnclassifiedExpense;
        var remainingTeacherCost = Math.Max(0m, breakEven.TeacherProjectedCost - breakEven.TeacherAccruedCost);
        var projectedProfit = breakEven.ProjectedProfit;
        var actualProfit = breakEven.ActualProfit;

        // Top 5 KPI cards
        RevenueMetricText.Text = string.Format(Vi, "{0:N0} đ", breakEven.ActualRevenue);
        RevenueSubText.Text = string.Format(Vi, "Dự thu: {0:N0} đ · Nợ: {1:N0} đ · HP: {2:N0} đ",
            breakEven.PotentialRevenue, uncollected, listedTuition);

        TeacherCostMetricText.Text = string.Format(Vi, "{0:N0} đ", breakEven.TeacherProjectedCost);
        TeacherCostSubText.Text = breakEven.TotalSessionsCount > 0
            ? string.Format(Vi, "Đã dạy: {0:N0} đ ({1}/{2} buổi) · Còn: {3:N0} đ",
                breakEven.TeacherAccruedCost, breakEven.CompletedSessionsCount, breakEven.TotalSessionsCount, remainingTeacherCost)
            : string.Format(Vi, "Đã phát sinh: {0:N0} đ · Dự kiến: {1:N0} đ",
                breakEven.TeacherAccruedCost, breakEven.TeacherProjectedCost);

        OtherCostMetricText.Text = string.Format(Vi, "{0:N0} đ", otherCosts);
        OtherCostSubText.Text = string.Format(Vi, "Cố định: {0:N0} đ · Biến đổi: {1:N0} đ",
            breakEven.LedgerFixedCost + breakEven.LedgerUnclassifiedExpense, breakEven.LedgerVariableCost);

        if (breakEven.BreakEvenReachable && breakEven.BreakEvenStudents.HasValue)
        {
            BreakEvenMetricText.Text = $"{breakEven.BreakEvenStudents.Value:N0} học viên";
            BreakEvenSubText.Text = string.Format(Vi, "Doanh thu hòa vốn: {0:N0} đ", breakEven.BreakEvenRevenue ?? 0m);
        }
        else
        {
            BreakEvenMetricText.Text = "Chưa đủ dữ liệu";
            BreakEvenSubText.Text = "Cần đồng bộ lịch dạy GV từ LMS";
        }

        NetProfitMetricText.Text = string.Format(Vi, "{0}{1:N0} đ", projectedProfit >= 0 ? "+" : "", projectedProfit);
        NetProfitMetricText.Foreground = projectedProfit >= 0
            ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
            : new SolidColorBrush(Color.FromRgb(239, 68, 68));
        NetProfitSubText.Text = string.Format(Vi, "Lãi thực thu hiện tại: {0}{1:N0} đ",
            actualProfit >= 0 ? "+" : "", actualProfit);

        // Header & Meta
        DetailClassHeaderText.Text = $"{breakEven.ClassCode} — {breakEven.ClassName}";
        var teacherLabel = string.IsNullOrWhiteSpace(breakEven.TeachersSummary) ? "Chưa phân công" : breakEven.TeachersSummary;
        DetailClassMetaText.Text = string.Format(
            Vi,
            "GV: {0} · Kỳ tính: {1:dd/MM/yyyy} – {2:dd/MM/yyyy} · Sĩ số: {3} HV ({4} đã đóng đủ)",
            teacherLabel,
            breakEven.From.AddHours(7),
            breakEven.To.AddHours(7).AddTicks(-1),
            breakEven.EnrolledStudents,
            breakEven.PaidStudents);

        // Accounting-grade breakdown rows
        var rows = new List<BreakdownRow>
        {
            new("Học phí niêm yết / 1 HV", "Mức học phí chuẩn của lớp", string.Format(Vi, "{0:N0} đ", listedTuition)),
            new("Tổng ưu đãi / giảm giá", breakEven.TotalDiscountAmount > 0 ? "Giảm trừ trực tiếp trên học phí" : "Không có ưu đãi",
                breakEven.TotalDiscountAmount > 0 ? string.Format(Vi, "−{0:N0} đ", breakEven.TotalDiscountAmount) : "0 đ"),
            new("Học phí bình quân / 1 HV", "Dự thu toàn lớp ÷ số HV ghi danh", string.Format(Vi, "{0:N0} đ", breakEven.AverageRevenuePerStudent)),
            new("Tổng doanh thu dự kiến lớp", $"{breakEven.EnrolledStudents} HV ghi danh (sau giảm giá)", string.Format(Vi, "{0:N0} đ", breakEven.PotentialRevenue)),
            new("Doanh thu thực đã thu", $"{breakEven.PaidStudents}/{breakEven.EnrolledStudents} HV đóng đủ · Còn nợ {uncollected:N0} đ",
                string.Format(Vi, "{0:N0} đ", breakEven.ActualRevenue)),
            new("(−) Chi phí giáo viên toàn khóa",
                breakEven.TotalSessionsCount > 0
                    ? string.Format(Vi, "{0}/{1} buổi ({2:0.##}/{3:0.##}h · ~{4:N0} đ/h) · Đã dạy: {5:N0} đ",
                        breakEven.CompletedSessionsCount, breakEven.TotalSessionsCount,
                        breakEven.CompletedHours, breakEven.PlannedHours,
                        breakEven.AverageTeacherHourlyRate, breakEven.TeacherAccruedCost)
                    : string.Format(Vi, "Đã phát sinh: {0:N0} đ", breakEven.TeacherAccruedCost),
                string.Format(Vi, "−{0:N0} đ", breakEven.TeacherProjectedCost)),
            new("(−) Chi phí cố định & khác", "Chi phí gán trực tiếp vào lớp trong sổ",
                string.Format(Vi, "−{0:N0} đ", breakEven.LedgerFixedCost + breakEven.LedgerUnclassifiedExpense)),
            new("(−) Chi phí biến đổi",
                breakEven.LedgerVariableCost > 0
                    ? string.Format(Vi, "Bình quân {0:N0} đ / HV", breakEven.VariableCostPerStudent)
                    : "0 đ / HV",
                string.Format(Vi, "−{0:N0} đ", breakEven.LedgerVariableCost)),
            new("(=) LỢI NHUẬN DỰ KIẾN TOÀN KHÓA", "Dự thu − Chi phí GV toàn khóa − Chi phí khác",
                string.Format(Vi, "{0}{1:N0} đ", projectedProfit >= 0 ? "+" : "", projectedProfit)),
            new("(=) LỢI NHUẬN THỰC THU HIỆN TẠI", "Thực thu − Chi phí GV đã dạy − Chi phí khác",
                string.Format(Vi, "{0}{1:N0} đ", actualProfit >= 0 ? "+" : "", actualProfit))
        };
        ClassBreakdownGrid.ItemsSource = rows;

        // Break-even verdict, progress bars & formula
        if (breakEven.BreakEvenReachable && breakEven.BreakEvenStudents is { } beStudents && beStudents > 0)
        {
            var beInt = (int)beStudents;
            var diffEnrolled = breakEven.EnrolledStudents - beInt;
            var diffPaid = breakEven.PaidStudents - beInt;

            if (diffEnrolled >= 0)
            {
                BreakEvenVerdictTitle.Text = diffEnrolled == 0
                    ? $"✓ ĐẠT ĐÚNG ĐIỂM HÒA VỐN ({breakEven.EnrolledStudents}/{beInt} HV)"
                    : $"✓ ĐÃ VƯỢT ĐIỂM HÒA VỐN (+{diffEnrolled} HV)";
                BreakEvenVerdictTitle.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            }
            else
            {
                BreakEvenVerdictTitle.Text = $"⚠ CHƯA HÒA VỐN · CÒN THIẾU {Math.Abs(diffEnrolled)} HỌC VIÊN";
                BreakEvenVerdictTitle.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }

            BreakEvenVerdictSubtitle.Text = diffPaid >= 0
                ? string.Format(Vi, "Đã thu đủ vốn thực tế ({0}/{1} HV đã đóng). Lãi dự kiến sau khi trừ chi phí GV: {2}{3:N0} đ.",
                    breakEven.PaidStudents, beInt, projectedProfit >= 0 ? "+" : "", projectedProfit)
                : string.Format(Vi, "Hiện có {0}/{1} HV đã đóng đủ tiền (cần thu thêm từ {2} HV nữa để hòa vốn tiền mặt).",
                    breakEven.PaidStudents, beInt, Math.Abs(diffPaid));

            EnrolledProgressLabel.Text = $"{breakEven.EnrolledStudents} / {beInt} HV";
            EnrolledProgressBar.Value = Math.Min(100, (double)breakEven.EnrolledStudents / beInt * 100.0);
            PaidProgressLabel.Text = $"{breakEven.PaidStudents} / {beInt} HV";
            PaidProgressBar.Value = Math.Min(100, (double)breakEven.PaidStudents / beInt * 100.0);

            FormulaStep1Text.Text = string.Format(Vi,
                "1. Biên đóng góp / 1 HV = {0:N0} đ (HP TB) − {1:N0} đ (biến phí) = {2:N0} đ / HV",
                breakEven.AverageRevenuePerStudent, breakEven.VariableCostPerStudent, breakEven.ContributionMarginPerStudent);
            FormulaStep2Text.Text = string.Format(Vi,
                "2. Tổng định phí lớp = {0:N0} đ (GV dự kiến) + {1:N0} đ (cố định khác) = {2:N0} đ",
                breakEven.TeacherProjectedCost, breakEven.LedgerFixedCost + breakEven.LedgerUnclassifiedExpense, breakEven.ProjectedFixedCost);
            FormulaStep3Text.Text = string.Format(Vi,
                "3. Số HV hòa vốn = ⌈ {0:N0} ÷ {1:N0} ⌉ = {2:N0} HV (Doanh thu hòa vốn: {3:N0} đ)",
                breakEven.ProjectedFixedCost, breakEven.ContributionMarginPerStudent, beStudents, breakEven.BreakEvenRevenue ?? 0m);
        }
        else
        {
            BreakEvenVerdictTitle.Text = "Chưa xác định được điểm hòa vốn";
            BreakEvenVerdictTitle.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            BreakEvenVerdictSubtitle.Text = "Lớp cần có dữ liệu lịch dạy giáo viên đồng bộ từ LMS và học phí dương để tính số HV hòa vốn.";
            EnrolledProgressLabel.Text = $"{breakEven.EnrolledStudents} / — HV";
            EnrolledProgressBar.Value = 0;
            PaidProgressLabel.Text = $"{breakEven.PaidStudents} / — HV";
            PaidProgressBar.Value = 0;
            FormulaStep1Text.Text = string.Format(Vi, "1. Học phí bình quân: {0:N0} đ / HV", breakEven.AverageRevenuePerStudent);
            FormulaStep2Text.Text = string.Format(Vi, "2. Chi phí GV đã đồng bộ: {0:N0} đ", breakEven.TeacherProjectedCost);
            FormulaStep3Text.Text = "3. Vui lòng chờ tự động đồng bộ LMS hoặc bấm Tải lại sau khi lớp có lịch dạy.";
        }

        AnalysisNoteText.Text = breakEven.Warnings.Count > 0
            ? string.Join("\n• ", breakEven.Warnings.Prepend("Lưu ý tính toán:")).Replace("Lưu ý tính toán:\n• ", "Lưu ý: ")
            : $"Biên đóng góp bình quân {breakEven.ContributionMarginPerStudent:N0} đ/học viên.";
    }

    public void SetFilterScope(string text) => FilterScopeText.Text = text;

    public void SetAnalysisNote(string text) => AnalysisNoteText.Text = text;

    private void UpdateDatePickerEnabledState()
    {
        if (FromDatePicker is null || ToDatePicker is null || FullCourseScopeCheckBox is null || ClassSelector is null)
            return;
        var lockDates = UseFullCourseScope && SelectedClassId.HasValue;
        FromDatePicker.IsEnabled = !lockDates;
        ToDatePicker.IsEnabled = !lockDates;
    }

    private static DateTime? ToBusinessUtcBoundary(DateTime? value) => value.HasValue
        ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Unspecified), CscaBusinessUtcOffset).UtcDateTime
        : null;

    private void FullCourseScope_Changed(object sender, RoutedEventArgs e)
    {
        UpdateDatePickerEnabledState();
        if (!_suppressFilterEvents) FiltersChanged?.Invoke(sender, e);
    }

    private void CostBreakEvenFilter_Changed(object sender, RoutedEventArgs e)
    {
        UpdateDatePickerEnabledState();
        if (!_suppressFilterEvents) FiltersChanged?.Invoke(sender, e);
    }

    private void RefreshCostBreakEven_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(sender, e);

    private void ClearCostBreakEvenClass_Click(object sender, RoutedEventArgs e)
    {
        if (ClassSelector.SelectedIndex < 0) return;
        ClassSelector.SelectedIndex = -1;
    }

    private void AllClassesBreakEvenGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents) return;
        if (AllClassesBreakEvenGrid.SelectedItem is ClassOverviewRow row && SelectedClassId != row.ClassId)
        {
            ClassSelector.SelectedValue = row.ClassId;
        }
    }
}
