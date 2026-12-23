using InternalManagement.Desktop.Services;
using static InternalManagement.Desktop.ViewModels.TodayCard;

namespace InternalManagement.Desktop.ViewModels;

public sealed record ReviewMetric(string Label, string Value, string Icon, string Tone, int Filter = -1, bool Active = false);
public sealed record TuitionClassChoice(ApiClient.TuitionClass? Item, string Display, bool Ending);
public sealed record TuitionRow(ApiClient.TuitionEnrollment Item, DateTime Today, TodayNote? Note)
{
    public ApiClient.FinanceReceivableItem Balance => Item.Balance;
    public string Status => Balance.OutstandingAmount <= 0 ? "Đã thu đủ" :
        Balance.LocalDueDate is not DateTime due ? "Chưa hẹn" :
        due.Date < Today ? "Quá hạn" : due.Date < Today.AddDays(7) ? "Trong 7 ngày" : "Còn nợ";
    public string Tone => Status switch
    {
        "Quá hạn" => "Red", "Trong 7 ngày" => "Orange", "Đã thu đủ" => "Green", "Còn nợ" => "Blue", _ => ""
    };
    public string Caption => $"{Item.StudentCode}  {Balance.ClassName}".Trim();
    public string NextAction => Note?.FollowUp is null ? "" : $"Hẹn {FollowUp}";
    public string Contact => Note?.ContactedAtUtc?.AddHours(7).ToString("dd/MM HH:mm") ?? "—";
    public string Due => Balance.LocalDueDate?.ToString("dd/MM/yyyy") ?? "—";
    public string FollowUp => Note?.FollowUp?.ToString("dd/MM/yyyy") ?? "—";
    public string Identity => Item.NeedsReview ? "Kiểm tra trùng" : Item.Linked ? "Đã liên kết" : "Riêng lẻ";
}

public sealed class TuitionReviewModel : ObservableViewModel
{
    private readonly ApiClient.TuitionReview _data;
    private readonly DateTime _today;
    private readonly TodayNoteStore? _store;
    private readonly Dictionary<Guid, TodayNote> _notes = [];
    private readonly ILookup<Guid, ApiClient.TuitionEnrollment> _profiles;
    private string _search = "";
    private int _mode;
    private TuitionClassChoice? _class;
    private TuitionRow? _selected;
    private string _note = "";
    private DateTime? _followUp;
    private string _message = "";
    private IReadOnlyList<TuitionRow> _rows = [];
    private string _analysis = "";
    private string _warning = "";

    public TuitionReviewModel(ApiClient.TuitionReview data, Guid? selectedStudent, string? noteDirectory = null)
    {
        _data = data;
        _today = data.AsOfUtc.AddHours(7).Date;
        _profiles = data.Enrollments.ToLookup(x => x.ProfileId);
        if (data.UserId is Guid user && user != Guid.Empty)
        {
            try
            {
                _store = new TodayNoteStore(data.CompanyId, user, noteDirectory);
                _notes = _store.Load();
            }
            catch (Exception) { _store = null; Message = "Không đọc được ghi chú trên máy này."; }
        }

        var debts = data.Enrollments.ToLookup(e => e.Balance.ClassId);
        Classes = new[] { new TuitionClassChoice(null, "Tất cả lớp", false) }.Concat(data.Classes.Select(c =>
        {
            var owed = debts[c.Id].Sum(e => e.Balance.OutstandingAmount);
            var ending = owed > 0 && c.EndDate?.AddHours(7).Date < _today.AddDays(7);
            return new TuitionClassChoice(c, $"{(ending ? "● " : "")}{c.Code} · {c.Name}", ending);
        }).OrderByDescending(c => c.Ending).ThenBy(c => c.Display)).ToList();
        _class = Classes[0];
        Rebuild(selectedStudent);
    }

    public IReadOnlyList<TuitionClassChoice> Classes { get; }
    public string Search { get => _search; set { if (_search == value) return; Set(ref _search, value); Rebuild(); } }
    public int Mode { get => _mode; set { if (_mode == value) return; Set(ref _mode, value); Rebuild(); } }
    public TuitionClassChoice? Class
    {
        get => _class;
        set
        {
            if (value is null || value == _class) return;
            Set(ref _class, value);
            Analysis = "";
            Warning = "";
            OnPropertyChanged(nameof(ClassCaption));
            Rebuild();
        }
    }

    public string ClassCaption => Class?.Item is { } c
        ? $"{(c.HasSchedule ? $"Còn {c.RemainingLessons} buổi" : "Chưa có lịch")}  ·  " +
          (c.EndDate is DateTime end ? $"Kết thúc {end.AddHours(7):dd/MM/yyyy}" : "Chưa có ngày kết thúc")
        : "● Lớp đã hoặc sắp kết thúc trong 7 ngày và còn nợ. Chọn lớp để xem lãi lỗ.";
    public System.Windows.Visibility AnalysisVisibility => string.IsNullOrEmpty(Analysis) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    public System.Windows.Visibility WarningVisibility => string.IsNullOrEmpty(Warning) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    public string Analysis { get => _analysis; private set { Set(ref _analysis, value); OnPropertyChanged(nameof(AnalysisVisibility)); } }
    public string Warning { get => _warning; private set { Set(ref _warning, value); OnPropertyChanged(nameof(WarningVisibility)); } }
    public IReadOnlyList<TuitionRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public IReadOnlyList<ReviewMetric> Metrics { get; private set; } = [];
    public string Summary => $"{Rows.Count} ghi danh   ·   Thu ròng {Money(Rows.Sum(r => r.Balance.PaidAmount))}";
    public string ProfileSummary => Selected is null ? "" :
        $"{Profile.Count()} lớp   ·   Tổng còn thu {Money(Profile.Sum(x => x.Balance.OutstandingAmount))}";
    public string Message { get => _message; set => Set(ref _message, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    public DateTime? FollowUp { get => _followUp; set => Set(ref _followUp, value); }
    public bool CanSave => _store is not null && Selected is not null;
    public bool CanContact => CanSave && Selected?.Balance.OutstandingAmount > 0;
    public TuitionRow? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(value, _selected)) return;
            _selected = value;
            OnPropertyChanged();
            Note = value?.Note?.Text ?? "";
            FollowUp = value?.Note?.FollowUp;
            if (_store is not null) Message = "";
            foreach (var prop in new[] { nameof(Profile), nameof(ProfileTitle), nameof(ProfileSummary), nameof(Detail), nameof(Preview), nameof(CanContact), nameof(CanSave) })
                OnPropertyChanged(prop);
        }
    }

    public IEnumerable<ApiClient.TuitionEnrollment> Profile => Selected is null ? [] : _profiles[Selected.Item.ProfileId];
    public string ProfileTitle => Selected is null ? "Chọn một học viên" :
        Selected.Balance.StudentName;
    public string Detail => Selected is not { } row ? "" :
        $"Học phí gốc {Money(row.Item.ListedFee)}   ·   Giảm {Money(row.Item.Discount)}   ·   Đã hoàn {Money(row.Balance.RefundedAmount)}   ·   Còn thu {Money(row.Balance.OutstandingAmount)}";
    public string Preview => Selected is not { } row ? "" : row.Balance.OutstandingAmount <= 0
        ? "Đã thu đủ. Không cần nhắc học phí."
        : DebtReminderHelper.BuildZaloReminderMessage(row.Balance, _today.AddHours(-7));

    private void Rebuild(Guid? student = null)
    {
        var id = student ?? Selected?.Balance.StudentId;
        var term = Search.Trim();
        var ending = Classes.Where(c => c.Ending).Select(c => c.Item!.Id).ToHashSet();
        var items = _data.Enrollments.Where(e => Class?.Item == null || e.Balance.ClassId == Class.Item.Id)
            .Select(e => new TuitionRow(e, _today, _notes.GetValueOrDefault(e.Balance.StudentId)))
            .Where(r => $"{r.Balance.StudentName} {r.Item.StudentCode} {r.Balance.ClassName}".Contains(term, StringComparison.CurrentCultureIgnoreCase));
        var scope = items.ToArray();
        ReviewMetric Tile(int filter, string label, string icon, string tone, string? status = null)
        {
            var due = scope.Where(r => r.Balance.OutstandingAmount > 0 && (status == null || r.Status == status)).ToList();
            return new($"{label} · {due.Count}", Money(due.Sum(r => r.Balance.OutstandingAmount)), icon, tone, filter, Mode == filter);
        }
        Metrics =
        [
            Tile(1, "Còn thu", "\uE8C7", "Blue"),
            Tile(2, "Quá hạn", "\uE7BA", "Red", "Quá hạn"),
            Tile(3, "Trong 7 ngày", "\uE787", "Orange", "Trong 7 ngày"),
            Tile(4, "Thiếu hạn", "\uE823", "Purple", "Chưa hẹn")
        ];
        OnPropertyChanged(nameof(Metrics));
        items = scope;
        items = Mode switch
        {
            1 => items.Where(r => r.Balance.OutstandingAmount > 0),
            2 => items.Where(r => r.Status == "Quá hạn"),
            3 => items.Where(r => r.Status == "Trong 7 ngày"),
            4 => items.Where(r => r.Status == "Chưa hẹn"),
            5 => items.Where(r => r.Item.NeedsReview),
            6 => items.Where(r => r.Balance.OutstandingAmount > 0 && ending.Contains(r.Balance.ClassId)),
            7 => items.Where(r => r.Balance.OutstandingAmount > 0 && r.Note?.FollowUp <= _today),
            _ => items
        };
        _rows = items.OrderBy(r => r.Balance.OutstandingAmount <= 0).ThenBy(r => r.Balance.DueDate ?? DateTime.MaxValue)
            .ThenBy(r => r.Balance.StudentName).ToArray();
        OnPropertyChanged(nameof(Rows));
        Selected = Rows.FirstOrDefault(r => r.Balance.StudentId == id) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(Summary));
    }

    public void SelectEnrollment(ApiClient.TuitionEnrollment item)
    {
        Search = "";
        Mode = 0;
        Class = Classes[0];
        Selected = Rows.FirstOrDefault(r => r.Balance.StudentId == item.Balance.StudentId);
    }

    public void Save(bool contacted)
    {
        if (_store is null || Selected is not { } row || (contacted && !CanContact)) return;
        var id = row.Balance.StudentId;
        var followUp = contacted && FollowUp?.Date <= _today ? null : FollowUp?.Date;
        var note = new TodayNote(Note.Trim(), followUp,
            contacted ? DateTime.UtcNow : row.Note?.ContactedAtUtc);
        try
        {
            _store.Save(id, note);
            _notes[id] = note;
            Rebuild(id);
            Message = contacted ? "Đã ghi nhận liên hệ trên máy này." : "Đã lưu trên máy này.";
        }
        catch (Exception) { Message = "Không thể lưu ghi chú. Kiểm tra quyền ghi."; }
    }

    public async Task LoadAnalysisAsync(ApiClient client)
    {
        if (Class?.Item is not { } c) return;
        Analysis = "Đang tính hiệu quả lớp…";
        try
        {
            var data = await client.GetCscaClassBreakEvenAsync(c.Id);
            if (Class?.Item?.Id != c.Id) return;
            if (data is null) { Analysis = "Chưa tải được số liệu lớp."; return; }
            var incomplete = !data.TeacherCostLastSyncedAt.HasValue || data.Warnings.Any(w =>
                w.Contains("chưa có đơn giá", StringComparison.OrdinalIgnoreCase) || w.Contains("chưa được phân bổ", StringComparison.OrdinalIgnoreCase));
            var label = incomplete ? "Tạm tính" : "Lãi/lỗ thực tế";
            Analysis = $"{data.EnrolledStudents} học viên   ·   Thu ròng {Money(data.ActualRevenue)}   ·   Chi phí GV {Money(data.TeacherAccruedCost)} / dự kiến {Money(data.TeacherProjectedCost)}   ·   " +
                $"Hòa vốn {data.BreakEvenStudents?.ToString("0") ?? "—"} HV   ·   {label} {Money(data.ActualProfit)}   ·   Dự kiến {Money(data.ProjectedProfit)}";
            Warning = string.Join(" ", data.Warnings);
        }
        catch (Exception ex)
        {
            if (Class?.Item?.Id == c.Id) Analysis = "Không tải được hiệu quả lớp. " + ex.Message;
        }
    }
}
