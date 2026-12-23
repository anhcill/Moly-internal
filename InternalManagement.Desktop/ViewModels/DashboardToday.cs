using System.Globalization;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.ViewModels;

public sealed record TodaySection(string Title, IReadOnlyList<TodayCard> Cards);

public sealed record TodayCard(ApiClient.TodayGroup Group, ApiClient.TodaySnapshot Snapshot, int DueNotes = 0)
{
    internal static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    public string Label => Group.Label;
    public string Value => Group.Key == "balance" && Group.Count == 0 ? "Chưa có quỹ"
        : Group.IsMoney ? Money(Group.Total) : Group.Count.ToString("N0", Vietnamese);
    public string Accent => Group.Key switch
    {
        "in" => "#059669",
        "net" when Group.Total < 0 => "#E05252",
        "overdue" or "out" or "mismatch" when Group.Count > 0 => "#E05252",
        "balance" or "net" => "#3683DD",
        _ => Group.Section == "tasks" && Group.Count > 0 ? "#CC7915" : "#72859F"
    };
    public string Hint => DueNotes > 0 ? $"{DueNotes} hẹn đến hạn" : Group.Key switch
    {
        "balance" => $"{Group.Count} quỹ và tài khoản",
        "in" or "out" or "net" => $"{Group.Count} giao dịch",
        "review" or "salary" => $"{Group.Count} kỳ lương",
        "bills" => "Gồm cả quá hạn",
        "lessons" => "Buổi đã kết thúc",
        "bank" => "Đã gán công ty",
        "sync" => "Chưa xử lý",
        "mismatch" => "Sổ so với bút toán",
        _ => $"{Group.Count} khoản học phí"
    };
    public static string Money(decimal value) => value.ToString("#,##0.##", Vietnamese) + " đ";

    public static IReadOnlyList<TodaySection> BuildSections(ApiClient.TodaySnapshot data)
    {
        var reminders = new Dictionary<Guid, TodayNote>();
        if (data.UserId is Guid actor && actor != Guid.Empty)
        {
            try { reminders = new TodayNoteStore(data.CompanyId, actor).Load(); }
            catch (Exception) { /* Details show the read error. Financial totals remain usable. */ }
        }
        var day = data.GeneratedAtUtc.AddHours(7).Date;
        return new[] { ("cash", "Tiền hôm nay"), ("due", "Cần thu và chi"), ("tasks", "Việc cần kiểm tra") }
            .Select(section => new TodaySection(section.Item2, data.Groups.Where(g => g.Section == section.Item1)
                .Select(g => new TodayCard(g, data, g.Rows.Count(row =>
                    reminders.TryGetValue(row.Id, out var note) && note.FollowUp <= day))).ToArray()))
            .Where(section => section.Cards.Count > 0).ToArray();
    }
}

public sealed class DashboardTodayDetails : ObservableViewModel
{
    private readonly TodayNoteStore? _store;
    private readonly Dictionary<Guid, TodayNote> _notes = [];
    private readonly TodayCard _card;
    private readonly List<TodayDetailRow> _all;
    private IReadOnlyList<TodayDetailRow> _rows = [];
    private TodayDetailRow? _selected;
    private string _message = "";
    private string _note = "";
    private DateTime? _date;
    private string _filter = "";

    public DashboardTodayDetails(TodayCard card)
    {
        _card = card;
        if (card.Snapshot.UserId is Guid actor && actor != Guid.Empty)
        {
            try
            {
                _store = new TodayNoteStore(card.Snapshot.CompanyId, actor);
                _notes = _store.Load();
            }
            catch (Exception)
            {
                _store = null;
                Message = "Không đọc được ghi chú trên máy này.";
            }
        }
        _all = card.Group.Rows.Select(r => new TodayDetailRow(r, _notes.GetValueOrDefault(r.Id))).ToList();
        Refresh();
    }

    public string Heading => _card.Label;
    public string Caption => _card.Group.Key switch
    {
        "balance" => "Chọn quỹ để xem các giao dịch gắn với quỹ hôm nay.",
        "net" => "Thực thu trừ thực chi. Không bao gồm chuyển quỹ nội bộ và điều chỉnh số dư.",
        "due" or "bills" => "Tính từ hôm nay đến hết ngày " + _card.Snapshot.GeneratedAtUtc.AddHours(7).AddDays(6).ToString("dd/MM/yyyy"),
        "bank" => "Sao kê chưa ghép không được cộng thêm vào dòng tiền.",
        "lessons" => "Buổi đã kết thúc có học viên chưa được điểm danh.",
        _ => "Dữ liệu lúc " + _card.Snapshot.GeneratedAtUtc.AddHours(7).ToString("HH:mm · dd/MM/yyyy") + " (giờ Việt Nam)"
    };
    public string Filter { get => _filter; set { if (_filter == value) return; Set(ref _filter, value); Refresh(); } }
    public IReadOnlyList<TodayDetailRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public string Summary => $"{Rows.Count}/{_all.Count} dòng" +
        (_card.Group.IsMoney ? "    ·    " + TodayCard.Money(Rows.Sum(x => x.Item.Amount ?? 0)) : "");
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    public DateTime? Date { get => _date; set => Set(ref _date, value); }
    public bool CanSave => _store is not null && Selected is not null;
    public TodayDetailRow? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            Set(ref _selected, value);
            Note = value?.Reminder?.Text ?? "";
            Date = value?.Reminder?.FollowUp;
            if (_store is not null) Message = "";
            OnPropertyChanged(nameof(CanSave));
            OnPropertyChanged(nameof(AccountRows));
        }
    }

    public IReadOnlyList<TodayDetailRow>? AccountRows => _card.Group.Key == "balance" && Selected is not null
        ? _card.Snapshot.Groups.FirstOrDefault(g => g.Key == "net")?.Rows
            .Where(r => r.AccountId == Selected.Item.Id).Select(r => new TodayDetailRow(r, null)).ToArray()
        : null;

    private void Refresh()
    {
        var id = Selected?.Item.Id;
        var term = Filter.Trim();
        Rows = _all.Where(x => string.IsNullOrEmpty(term)
                || $"{x.Item.Title} {x.Item.Detail} {x.Item.Id} {x.Reminder?.Text}".Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(r => r.Reminder?.FollowUp ?? DateTime.MaxValue).ToList();
        Selected = Rows.FirstOrDefault(r => r.Item.Id == id) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(Summary));
    }

    public void Save()
    {
        if (_store is null || Selected is not { } row) return;
        var note = new TodayNote(Note.Trim(), Date?.Date, row.Reminder?.ContactedAtUtc);
        try
        {
            _store.Save(row.Item.Id, note);
            _all[_all.IndexOf(row)] = row with { Reminder = note };
            Refresh();
            Message = "Đã lưu trên máy này.";
        }
        catch (Exception) { Message = "Không lưu được. Kiểm tra quyền ghi trên máy."; }
    }
}

public sealed record TodayDetailRow(ApiClient.TodayRow Item, TodayNote? Reminder)
{
    public string When => Item.AtUtc?.AddHours(7).ToString("dd/MM/yyyy HH:mm") ?? "—";
    public string Amount => Item.Amount is decimal amount ? TodayCard.Money(amount) : "—";
    public string FollowUp => Reminder?.FollowUp?.ToString("dd/MM/yyyy") ?? (string.IsNullOrEmpty(Reminder?.Text) ? "" : "Có ghi chú");
}
