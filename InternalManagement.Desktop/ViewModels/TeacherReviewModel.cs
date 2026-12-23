using InternalManagement.Desktop.Services;
using static InternalManagement.Desktop.ViewModels.TodayCard;

namespace InternalManagement.Desktop.ViewModels;

public sealed record ReviewedLesson(ApiClient.FinanceMolyTeacherSessionItem Session, bool Cancelled, DateTime AsOf)
{
    public decimal Earned => Cancelled ? 0 : Session.AccruedAmount;
    public decimal Settled => Cancelled ? 0 : Session.EffectiveSettledAmount;
    public decimal Outstanding => Earned - Settled;
    public bool MissingAttendance => !Cancelled && !Session.IsManualSession && Session.AttendanceRequired == true
        && Session.EndTime <= AsOf && (!Session.CheckInAt.HasValue || !Session.CheckOutAt.HasValue)
        && string.IsNullOrWhiteSpace(Session.AdminOverrideStatus);
    public string State => Cancelled ? "Đã hủy" : MissingAttendance ? "Chưa chốt công" :
        Session.PayrollEligible == false ? "Chưa đủ điều kiện" :
        Session.IsCompleted ? "Đã dạy" : "Dự kiến";
    public string Tone => Cancelled ? "Red" : MissingAttendance || Session.PayrollEligible == false
        ? "Orange" : Session.IsCompleted ? "Green" : "Blue";
    public string Adjustment => string.Join(" · ", new[]
    {
        Session.BonusAmount != 0 ? $"Thưởng {Money(Session.BonusAmount)}" : null,
        Session.DeductionAmount != 0 ? $"Khấu trừ {Money(Session.DeductionAmount)}" : null,
        Session.CustomAmount is decimal value ? $"Ghi đè {Money(value)}" : null,
        Session.SessionOverrideNote, Session.AdminOverrideNote
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public sealed record ReviewedPayout(ApiClient.FinanceTeacherPayoutHistoryItem Payment,
    decimal Allocated, bool InMonth)
{
    public string Period => InMonth ? "Trong tháng" : "Khác tháng";
    public string SyncLabel => Payment.LmsSyncStatus?.ToLowerInvariant() switch
    {
        "synced" => "Đã đồng bộ", "pending" => "Đang chờ", "failed" => "Lỗi đồng bộ",
        "skipped" => "Bỏ qua", _ => Payment.LmsSyncStatus ?? "—"
    };
    public string ProofTone => Payment.HasProof ? "Green" : "";
    public string Proof => Payment.HasProof ? "Có chứng từ" : "Chưa có";
}

public sealed class TeacherReviewModel : ObservableViewModel
{
    private readonly ApiClient.FinanceWorkspaceReportItem _report;
    private readonly ApiClient.FinanceTeacherCostItem _teacher;
    private DateTime _month;
    private ReviewedLesson? _selected;
    private bool _onlySelected;
    private IReadOnlyList<ReviewedPayout> _payouts = [];
    private IReadOnlyList<ReviewedLesson> _lessons = [];
    private string _summary = "";
    private string _reconciliation = "";

    public TeacherReviewModel(ApiClient.FinanceWorkspaceReportItem report, ApiClient.FinanceTeacherCostItem teacher, DateTime month)
    {
        _report = report;
        _teacher = teacher;
        _month = new DateTime(month.Year, month.Month, 1);
        Rebuild();
    }

    public IReadOnlyList<ReviewMetric> Metrics { get; private set; } = [];
    public string Title => $"{_teacher.TeacherName}   ·   Tháng {_month:MM/yyyy}";
    public string Adjustments => $"Lũy kế giáo viên   ·   Thưởng {Money(_teacher.BonusAmount)}   ·   Khấu trừ {Money(_teacher.DeductionAmount)}   ·   Còn trả {Money(_teacher.UnpaidEarned)}";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string Reconciliation { get => _reconciliation; private set => Set(ref _reconciliation, value); }
    public IReadOnlyList<ReviewedLesson> Lessons { get => _lessons; private set => Set(ref _lessons, value); }
    public IReadOnlyList<ReviewedPayout> Payouts { get => _payouts; private set => Set(ref _payouts, value); }
    public bool OnlySelected
    {
        get => _onlySelected;
        set { Set(ref _onlySelected, value); RefreshPayments(); }
    }
    public ReviewedLesson? Selected
    {
        get => _selected;
        set { Set(ref _selected, value); RefreshPayments(); }
    }

    public void Move(int delta)
    {
        var next = _month.AddMonths(delta);
        if (next.Year is < 2000 or > 2100) return;
        _month = next;
        Rebuild();
    }

    private void Rebuild()
    {
        OnPropertyChanged(nameof(Title));
        var start = _month.AddHours(-7);
        var end = _month.AddMonths(1).AddHours(-7);
        var asOf = _report.AsOf == default ? DateTime.UtcNow : _report.AsOf;
        // A rescheduled LMS lesson keeps its identifier. Never infer duplicates from equal names or times.
        Lessons = _report.TeacherSessionDetails.Select(s => new ReviewedLesson(s, false, asOf))
            .Concat(_report.CancelledTeacherSessions.Select(s => new ReviewedLesson(s, true, asOf)))
            .Where(l => l.Session.EmployeeId == _teacher.EmployeeId)
            .GroupBy(l => l.Session.SessionLmsId > 0 && !l.Session.IsManualSession
                ? $"{l.Session.TeacherLmsId}:{l.Session.ClassLmsId}:{l.Session.SessionLmsId}" : l.Session.SnapshotId.ToString("N"))
            .Select(g => g.OrderByDescending(l => l.Session.SyncedAt).ThenByDescending(l => l.Cancelled).First())
            .Where(l => l.Session.StartTime >= start && l.Session.StartTime < end)
            .OrderBy(l => l.Session.StartTime).ToArray();
        Selected = Lessons.FirstOrDefault();
        var accrued = Lessons.Sum(l => l.Earned);
        var settled = Lessons.Sum(l => l.Settled);
        var pending = Lessons.Count(l => l.MissingAttendance);
        Summary = $"{Lessons.Count(l => l.Cancelled)} buổi hủy   ·   {pending} chưa chốt công";
        Metrics =
        [
            new("Buổi trong tháng", Lessons.Count(l => !l.Cancelled).ToString(), "\uE787", "Blue"),
            new("Lương phát sinh", Money(accrued), "\uE8C7", "Purple"),
            new("Đã quyết toán", Money(settled), "\uE73E", "Green"),
            new("Còn phải trả", Money(accrued - settled), "\uE823", "Orange")
        ];
        OnPropertyChanged(nameof(Metrics));
        var events = _report.TeacherPaymentHistories.Where(p => p.EmployeeId == _teacher.EmployeeId && !p.IsAdvance).ToList();
        var inMonth = events.Where(p => p.PaidAt >= start && p.PaidAt < end).ToList();
        var ids = Lessons.Where(l => !l.Cancelled).Select(l => l.Session.SnapshotId).ToHashSet();
        var links = _report.TeacherSettlementLinks.Where(a => ids.Contains(a.SnapshotId)).ToLookup(a => a.PaymentId);
        var assigned = inMonth.Sum(p => links[p.Id].Sum(a => a.Amount));
        var other = events.Where(p => p.PaidAt < start || p.PaidAt >= end).Sum(p => links[p.Id].Sum(a => a.Amount));
        var confirmed = inMonth.Sum(p => p.CashAmount + p.AdvanceAppliedAmount);
        Reconciliation = $"Chi trong tháng {Money(inMonth.Sum(p => p.CashAmount))} + cấn ứng {Money(inMonth.Sum(p => p.AdvanceAppliedAmount))}. " +
            $"Phân bổ vào buổi tháng này {Money(assigned)}, phần khác hoặc chưa phân bổ {Money(confirmed - assigned)}. " +
            $"Buổi tháng này được chi khác tháng {Money(other)}. Chênh với xác nhận LMS {Money(settled - assigned - other)}.";
    }

    private void RefreshPayments()
    {
        var ids = Lessons.Where(l => !OnlySelected || l == Selected).Select(l => l.Session.SnapshotId).ToHashSet();
        var links = _report.TeacherSettlementLinks.Where(a => ids.Contains(a.SnapshotId)).ToLookup(a => a.PaymentId);
        Payouts = _report.TeacherPaymentHistories.Where(p => p.EmployeeId == _teacher.EmployeeId && !p.IsAdvance)
            .Select(p => new ReviewedPayout(p, links[p.Id].Sum(x => x.Amount),
                p.LocalPaidAt >= _month && p.LocalPaidAt < _month.AddMonths(1)))
            .Where(p => p.Allocated > 0 || (!OnlySelected && p.InMonth)).OrderByDescending(p => p.Payment.PaidAt).ToArray();
    }
}
