using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;
using static InternalManagement.Desktop.Services.ApiClient;

namespace InternalManagement.Desktop.Views;

public partial class MonthEndWindow : Window
{
    private readonly ApiClient _api;
    private readonly CancellationTokenSource _lifetime = new();
    private static DateTime Today => DateTime.UtcNow.AddHours(7).Date;
    private DateTime _month = new DateTime(Today.Year, Today.Month, 1).AddMonths(-1);
    private MonthReport? _view;
    private Allocation[] _lines = [];
    private Guid _operation = Guid.NewGuid();
    private string? _pending;
    public bool Changed { get; private set; }

    private sealed record SummaryLine(string Title, string Detail, decimal Amount);

    private sealed class Allocation(Disbursement batch, SalaryLine slip, IReadOnlyList<CostTarget> targets, bool editable)
    {
        public Disbursement Batch => batch;
        public SalaryLine Slip => slip;
        public string Day => batch.PaidAt.AddHours(7).ToString("dd/MM/yyyy");
        public bool Editable => editable;
        public IReadOnlyList<CostTarget> Targets { get; } = targets.Count > 0 ? targets :
            [new(slip.CostCenter, slip.TargetId, slip.Target)];
        public CostTarget? Selected { get; set; } = targets.FirstOrDefault(t => t.CostCenter == slip.CostCenter &&
            t.TargetId == slip.TargetId) ?? new(slip.CostCenter, slip.TargetId, slip.Target);
    }

    public MonthEndWindow(ApiClient api)
    {
        InitializeComponent();
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        _api = api;
        PostingDate.SelectedDate = Today;
        Loaded += async (_, _) => { if (_view == null) await LoadAsync(_month); };
        Closed += (_, _) => _lifetime.Cancel();
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (!Root.IsEnabled) return;
        Root.IsEnabled = false;
        try { await work(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested) return;
            Lock.IsEnabled = false;
            Badge.Text = "Cần kiểm tra";
            Status.Text = ex.Message;
        }
        finally { Root.IsEnabled = true; }
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "MOLY · Đóng kỳ",
        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async Task LoadAsync(DateTime month)
    {
        if (_view is { Locked: false } && (_lines.Any(l => l.Selected?.CostCenter != l.Slip.CostCenter) || Accrue.IsChecked == true)
            && !Confirm("Tải lại sẽ bỏ các lựa chọn chưa lưu. Tiếp tục?")) return;
        await RunAsync(async () =>
        {
            Badge.Text = "Đang tải";
            Status.Text = $"Đang đối chiếu tháng {month:MM/yyyy}…";
            var result = await _api.MonthEndAsync<MonthReport>(month, "", null, _lifetime.Token);
            if (month != _month) ClearForm();
            Render(result);
        });
    }

    private async void Prev_Click(object sender, RoutedEventArgs e) => await LoadAsync(_month.AddMonths(-1));
    private async void Next_Click(object sender, RoutedEventArgs e) => await LoadAsync(_month.AddMonths(1));
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(_month);
    private void Tab_Click(object sender, RoutedEventArgs e) => SelectTab((Button)sender);

    private void SelectTab(Button tab)
    {
        if (tab != Review && _view is { Issues.Count: > 0 }) Foot.Text = "Hoàn tất đối soát để phân bổ và khóa tháng.";
        if (tab == Review && Issues.SelectedItem is ClosingIssue current) Foot.Text = $"{current.Title}   ·   {current.Detail}";
        Metrics.Visibility = tab == Changes ? Visibility.Collapsed : Visibility.Visible;
        if (tab == Changes) Status.Text = "Xem bút toán bổ sung theo ngày ghi sổ. Báo cáo tháng gốc được giữ nguyên.";
        else if (_view is { Locked: true } saved)
            Status.Text = $"Đã chốt bởi {saved.ClosedBy} lúc {saved.ClosedAt?.AddHours(7):HH:mm · dd/MM/yyyy}";
        foreach (var (button, page) in new[] { (Review, ReviewPage), (Salary, SalaryPage), (Changes, ChangesPage) })
        {
            page.Visibility = button == tab ? Visibility.Visible : Visibility.Collapsed;
            button.SetResourceReference(StyleProperty, button == tab ? "PrimaryGradientButton" : "OutlineButton");
        }
    }

    internal void Render(MonthReport view)
    {
        _view = view;
        _month = new DateTime(view.Year, view.Month, 1);
        Period.Text = _month.ToString("MM / yyyy");
        Prev.IsEnabled = _month > new DateTime(2020, 1, 1);
        Next.IsEnabled = _month.AddMonths(1) <= Today;
        var pnl = view.Pnl;
        Metrics.ItemsSource = new ReviewMetric[]
        {
            new("Doanh thu", TodayCard.Money(pnl.Revenue), "\uE8C7", "Blue"),
            new("Giá vốn", TodayCard.Money(pnl.CostOfGoodsSold), "\uE7B8", "Orange"),
            new("Chi phí hoạt động", TodayCard.Money(pnl.OperatingExpenses), "\uE823", "Purple"),
            new("Lợi nhuận ròng", TodayCard.Money(pnl.NetProfit), "\uE9D2", pnl.NetProfit < 0 ? "Red" : "Green")
        };
        var count = view.Issues.Count;
        if (count == 0 && view.Locked) Review.ToolTip = "Xem báo cáo gốc và tổng lương theo nơi nhận";
        else Review.ToolTip = null;
        Badge.Text = view.Locked ? "Đã khóa" : count > 0 ? $"{count} mục cần xử lý" : view.CanClose ? "Sẵn sàng khóa" : "Đang mở";
        Status.Text = view.Locked ? $"Đã chốt bởi {view.ClosedBy} lúc {view.ClosedAt?.AddHours(7):HH:mm · dd/MM/yyyy}   /   Biên ròng {pnl.NetMarginPercent:N1}%"
            : count > 0 ? "Xử lý các mục bên dưới rồi tải lại để kiểm tra trước khi khóa."
            : _month.AddMonths(1) > Today ? "Chỉ khóa được sau khi tháng kết thúc."
            : !view.CanClose ? "Tài khoản chỉ có quyền xem kỳ này." : "Đã đối soát. Kiểm tra phân bổ lương trước khi lưu báo cáo.";
        Review.Content = count == 0 ? "Tổng kết" : $"Đối soát  ·  {count}";
        Filter.ItemsSource = new[] { "Tất cả nhóm" }.Concat(view.Issues.Select(i => i.Label).Distinct()).ToArray();
        Filter.SelectedIndex = 0;
        ShowIssues();
        FilterBar.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Issues.Visibility = FilterBar.Visibility;
        Overview.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var summary = new List<SummaryLine>
        {
            new("Lãi gộp", "Doanh thu trừ giá vốn", pnl.GrossProfit),
            new("Lợi nhuận ròng", "Lãi gộp trừ chi phí hoạt động", pnl.NetProfit),
            new("Lương thực chi", $"{view.Disbursements.Count} phiếu chi · theo dõi riêng dòng tiền", view.Disbursements.Sum(p => p.Amount))
        };
        if (view.Locked)
        {
            foreach (var group in view.Disbursements.SelectMany(p => p.Lines)
                .GroupBy(l => new { l.CostCenter, l.TargetId, l.Target }).OrderByDescending(g => g.Sum(l => l.Amount)))
                summary.Add(new("Phân bổ lương", $"{group.Key.Target} · {group.Count()} phiếu", group.Sum(l => l.Amount)));
        }
        Breakdown.ItemsSource = summary;
        NoIssue.Text = view.Locked ? "Báo cáo gốc đã lưu. Xem các bút toán bổ sung trong mục Điều chỉnh."
            : "Đã đối soát xong. Tổng lương thực chi được trình bày riêng để tránh cộng hai lần.";
        _lines = view.Disbursements.SelectMany(p => p.Lines.Select(l => new Allocation(p, l, view.Targets, view.CanClose))).ToArray();
        Salary.Content = $"Phân bổ lương  ·  {_lines.Length}";
        Salary.IsEnabled = _lines.Length > 0;
        SalaryNote.Text = $"{view.Disbursements.Count} phiếu chi  ·  {TodayCard.Money(view.Disbursements.Sum(x => x.Amount))}  ·  " +
            (view.Locked ? "Đã lưu theo từng phiếu lương." : "Chọn một nơi nhận cho mỗi phiếu. Phân bổ không tạo phiếu chi mới.");
        Lines.ItemsSource = _lines;
        Changes.Visibility = view.Locked ? Visibility.Visible : Visibility.Collapsed;
        Changes.Content = $"Điều chỉnh  ·  {view.Adjustments.Count}";
        History.ItemsSource = view.Adjustments;
        Form.Visibility = view.CanAdjust ? Visibility.Visible : Visibility.Collapsed;
        Lock.Visibility = view.Locked ? Visibility.Collapsed : Visibility.Visible;
        Lock.IsEnabled = view.CanClose;
        Accrue.Visibility = view.PayrollToRecognize > 0 && view.CanClose ? Visibility.Visible : Visibility.Collapsed;
        Accrue.Content = $"Ghi thêm {TodayCard.Money(view.PayrollToRecognize)} chi phí lương (Nợ 642 / Có 334)";
        Accrue.IsChecked = false;
        Foot.Text = view.Locked ? "Chỉ ghi điều chỉnh vào kỳ sau còn mở." :
            view.PayrollToRecognize > 0 && view.CanClose ? "Chỉ chọn nếu khoản thực lĩnh này chưa được hạch toán chi phí ở kỳ khác."
            : $"Lãi gộp {TodayCard.Money(pnl.GrossProfit)}   /   Biên lợi nhuận ròng {pnl.NetMarginPercent:N1}%";
        SelectTab(Review);
        if (Issues.SelectedItem is ClosingIssue item) Foot.Text = $"{item.Title}   ·   {item.Detail}";
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ShowIssues();
    private void ShowIssues()
    {
        if (_view == null) return;
        Issues.ItemsSource = _view.Issues.Where(i => Filter.SelectedIndex <= 0 || i.Label == Filter.SelectedItem as string).ToArray();
        if (Issues.HasItems) Issues.SelectedIndex = 0;
    }

    private void Issue_Changed(object sender, SelectionChangedEventArgs e)
    {
        Post.IsEnabled = Issues.SelectedItem is ClosingIssue { Code: "missing-journal" };
        if (Issues.SelectedItem is ClosingIssue issue) Foot.Text = $"{issue.Title}   ·   {issue.Detail}";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var id = SalaryPage.Visibility == Visibility.Visible ? (Lines.SelectedItem as Allocation)?.Batch.TransactionId
            : (Issues.SelectedItem as ClosingIssue)?.SourceId;
        if (id == null) { Foot.Text = "Chọn một dòng để sao chép mã."; return; }
        try { Clipboard.SetText(id.Value.ToString()); Foot.Text = $"Đã sao chép mã {id}"; }
        catch (System.Runtime.InteropServices.COMException) { Foot.Text = id.ToString(); }
    }

    private async void Post_Click(object sender, RoutedEventArgs e)
    {
        if (Issues.SelectedItem is not ClosingIssue { Code: "missing-journal" } item ||
            !Confirm($"Lập bút toán tự động theo giao dịch {item.Title} ({item.Amount:N0} đ)?")) return;
        await RunAsync(async () =>
        {
            var report = await _api.MonthEndAsync<MonthReport>(_month, $"/journals/{item.SourceId}", new {}, _lifetime.Token);
            Changed = true;
            Render(report);
        });
    }

    private async void Lock_Click(object sender, RoutedEventArgs e)
    {
        if (_view is not { CanClose: true } view) return;
        var recognizePayroll = Accrue.IsChecked == true;
        var extra = recognizePayroll ? view.PayrollToRecognize : 0;
        if (!Confirm($"Khóa tháng {_month:MM/yyyy} cho toàn công ty?\n\n" +
            $"Phân bổ {_lines.Length} phiếu lương, trong đó {_lines.Count(l => l.Selected?.CostCenter == "Overhead")} phiếu vào chi phí chung.\n" +
            $"Chi phí lương ghi thêm {extra:N0} đ. Lợi nhuận sau khóa {view.Pnl.NetProfit - extra:N0} đ.\n\n" +
            "Không thể sửa sổ tháng này sau khi khóa. Điều chỉnh sẽ vào kỳ sau.")) return;
        var assignments = _lines.Select(l => new { l.Slip.PayslipId, CostCenter = l.Selected?.CostCenter, TargetId = l.Selected?.TargetId }).ToArray();
        await RunAsync(async () =>
        {
            var report = await _api.MonthEndAsync<MonthReport>(_month, "/close",
                new { view.Revision, assignments, recognizePayroll }, _lifetime.Token);
            Changed = true;
            Render(report);
        });
    }

    private void ClearForm()
    {
        Reason.Clear(); Amount.Clear(); Debit.Clear(); Credit.Clear();
        PostingDate.SelectedDate = Today;
        _operation = Guid.NewGuid();
        _pending = null;
    }

    private async void Adjust_Click(object sender, RoutedEventArgs e)
    {
        if (_view?.CanAdjust != true) return;
        if (PostingDate.SelectedDate is not DateTime date || date < _month.AddMonths(1) || date > Today ||
            !decimal.TryParse(Amount.Text.Trim(), NumberStyles.AllowThousands, CultureInfo.GetCultureInfo("vi-VN"), out var amount)
            || amount <= 0 || string.IsNullOrWhiteSpace(Reason.Text) || string.IsNullOrWhiteSpace(Debit.Text) ||
            string.IsNullOrWhiteSpace(Credit.Text) || Debit.Text.Trim() == Credit.Text.Trim())
        {
            Status.Text = "Chọn ngày thuộc kỳ sau đến hôm nay, nhập hai tài khoản khác nhau, số tiền dương và lý do.";
            return;
        }
        var postingDate = DateOnly.FromDateTime(date);
        var debitAccount = Debit.Text.Trim();
        var creditAccount = Credit.Text.Trim();
        var reason = Reason.Text.Trim();
        var message = $"Ghi điều chỉnh cho {_month:MM/yyyy} vào ngày {date:dd/MM/yyyy}?\nNợ {debitAccount} / Có {creditAccount} · {amount:N0} đ\n{reason}";
        if (!Confirm(message)) return;
        if (_pending != message) _operation = Guid.NewGuid();
        _pending = message;
        await RunAsync(async () =>
        {
            await _api.MonthEndAsync<MonthChange>(_month, "/adjustments",
                new { operationId = _operation, postingDate, amount, debitAccount, creditAccount, reason }, _lifetime.Token);
            Changed = true;
            ClearForm();
            Render(await _api.MonthEndAsync<MonthReport>(_month, "", null, _lifetime.Token));
            SelectTab(Changes);
        });
    }
}
