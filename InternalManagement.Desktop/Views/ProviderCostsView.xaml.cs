using InternalManagement.Desktop.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace InternalManagement.Desktop.Views;

public partial class ProviderCostsView : UserControl
{
    private sealed record Entry(CostReport Report, string Time)
    {
        public string Name => Report.Name;
        public string Status => Report.Status;
        public string Amount => Report.Amount;
    }

    private readonly ProviderCosts _reader = new();
    private readonly ServerCenterCacheStore _cache = new();
    private readonly Dictionary<CostSource, Entry> _entries = [];
    private ProviderSettings _settings = new();
    private CancellationTokenSource? _load;
    private Guid _actor;
    private string _month = "";

    public ProviderCostsView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => Reset();
    }

    internal void SetActor(Guid actor)
    {
        if (_actor == actor) return;
        _actor = actor;
        Reset();
    }

    private void Reset()
    {
        _load?.Cancel();
        _load = null;
        Busy(false);
        _settings = new();
        _entries.Clear();
        Feedback.Text = Summary.Text = Period.Text = DetailTitle.Text = Explanation.Text = "";
        Sources.ItemsSource = Breakdown.ItemsSource = null;
        Setup.IsExpanded = false;
        FillForm();
        if (_actor == Guid.Empty || !IsVisible) return;
        try
        {
            _settings = new ProviderSettingsStore(_actor).Load();
            FillForm();
            Setup.IsExpanded = _settings == new ProviderSettings();
        }
        catch
        {
            Feedback.Text = "Không mở được cấu hình đã lưu. Lưu cấu hình mới sẽ thay thế toàn bộ khóa cũ.";
            Setup.IsExpanded = true;
        }
        InitializeMonth(DateTimeOffset.UtcNow);
    }

    private void FillForm()
    {
        CloudAccount.Text = _settings.CloudAccount;
        VercelTeam.Text = _settings.VercelTeam;
        StorageRate.Text = _settings.StorageRate?.ToString(CultureInfo.InvariantCulture) ?? "";
        TrafficRate.Text = _settings.TrafficRate?.ToString(CultureInfo.InvariantCulture) ?? "";
        CloudToken.Clear();
        VercelToken.Clear();
        BunnyKey.Clear();
        RemoveCloud.IsChecked = RemoveBunny.IsChecked = RemoveVercel.IsChecked = false;
    }

    private static decimal? Rate(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (decimal.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var price)) return price;
        throw new ArgumentException("Đơn giá cần là số không âm, ví dụ 0.01.");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_actor == Guid.Empty || !IsVisible || _load != null) return;
        try
        {
            var account = RemoveCloud.IsChecked == true ? "" : CloudAccount.Text.Trim();
            var team = RemoveVercel.IsChecked == true ? "" : VercelTeam.Text.Trim();
            bool clearBunny = RemoveBunny.IsChecked == true;
            string Key(PasswordBox box, string previous) => box.Password.Length == 0 ? previous : box.Password.Trim();
            var next = new ProviderSettings(account,
                RemoveCloud.IsChecked == true ? "" : Key(CloudToken, account == _settings.CloudAccount ? _settings.CloudToken : ""),
                clearBunny ? "" : Key(BunnyKey, _settings.BunnyKey),
                clearBunny ? null : Rate(StorageRate.Text), clearBunny ? null : Rate(TrafficRate.Text), team,
                RemoveVercel.IsChecked == true ? "" : Key(VercelToken, team == _settings.VercelTeam ? _settings.VercelToken : ""));
            new ProviderSettingsStore(_actor).Save(next);
            _settings = next;
            FillForm();
            InitializeMonth(DateTimeOffset.UtcNow);
            Setup.IsExpanded = false;
            Feedback.Text = "Đã lưu trên máy. Nhấn tải để lấy số liệu.";
        }
        catch (ArgumentException ex) { Feedback.Text = ex.Message; }
        catch { Feedback.Text = "Không thể lưu cấu hình. Kiểm tra quyền ghi của tài khoản Windows."; }
    }

    private void InitializeMonth(DateTimeOffset now)
    {
        _month = now.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        Period.Text = $"Chi phí dịch vụ   /   {_month}";
        foreach (var (source, configured) in new[] {
            (CostSource.R2, _settings.CloudToken != ""), (CostSource.Bunny, _settings.BunnyKey != ""),
            (CostSource.Vercel, _settings.VercelToken != ""), (CostSource.Ai, true) })
            _entries[source] = new(new(source, configured ? "Chưa tải" : "Chưa cấu hình"), "—");

        var cached = _cache.LoadProviderCosts(_actor, _month);
        if (cached?.Entries is { Length: > 0 })
        {
            foreach (var item in cached.Entries)
            {
                if (item.Report is not null)
                    _entries[item.Report.Source] = new(item.Report, item.Time);
            }
            Feedback.Text = $"Đang hiển thị bản lưu cục bộ (lúc {cached.SavedAt:HH:mm dd/MM/yyyy}). Nhấn tải để đồng bộ mới.";
        }
        Render(CostSource.R2);
    }

    private void Busy(bool loading)
    {
        Setup.IsEnabled = FetchCloud.IsEnabled = FetchAi.IsEnabled = !loading;
        Stop.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Cloud_Click(object sender, RoutedEventArgs e) =>
        await Load(CostSource.R2, CostSource.Bunny, CostSource.Vercel);

    private async void Ai_Click(object sender, RoutedEventArgs e) => await Load(CostSource.Ai);
    private void Cancel_Click(object sender, RoutedEventArgs e) => _load?.Cancel();

    private async Task Load(params CostSource[] sources)
    {
        if (_actor == Guid.Empty || !IsVisible || _load != null) return;
        using var load = _load = new CancellationTokenSource();
        Busy(true);
        var now = DateTimeOffset.UtcNow;
        if (now.ToString("MM/yyyy", CultureInfo.InvariantCulture) != _month) InitializeMonth(now);
        foreach (var source in sources) _entries[source] = new(new(source, "Đang tải…"), "—");
        Render(sources[0]);
        try
        {
            await Task.WhenAll(sources.Select(async source =>
            {
                CostReport report;
                try { report = await _reader.Read(source, _settings, now, load.Token); }
                catch (OperationCanceledException) { report = new(source, "Đã hủy"); }
                if (_load != load) return;
                _entries[source] = new(report, report.Lines == null ? "—" : now.ToString("dd/MM HH:mm"));
                Render((Sources.SelectedItem as Entry)?.Report.Source ?? sources[0]);
            }));
            if (_load == load && !load.IsCancellationRequested)
            {
                _cache.SaveProviderCosts(
                    _actor,
                    _month,
                    _entries.Values.Select(e => new CachedProviderCostEntry(e.Report, e.Time)).ToList());
                Feedback.Text = $"Đã đồng bộ và lưu cục bộ lúc {DateTime.Now:HH:mm:ss dd/MM/yyyy}.";
            }
        }
        finally
        {
            if (_load == load) { _load = null; Busy(false); }
        }
    }

    private void Render(CostSource selected)
    {
        var estimates = _entries.Values.Where(x => x.Report.Source != CostSource.Vercel && x.Report.Cost.HasValue).ToArray();
        decimal? estimate = estimates.Length == 0 ? null : estimates.Sum(x => x.Report.Cost);
        Summary.Text = $"Ước tính ({estimates.Length}/3 nguồn)   {CostReport.Money(estimate)} USD      •      Vercel   {_entries[CostSource.Vercel].Amount} USD";
        Sources.ItemsSource = _entries.Values.ToArray();
        Sources.SelectedItem = _entries[selected];
    }

    private void Source_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Sources.SelectedItem is not Entry entry) return;
        var report = entry.Report;
        DetailTitle.Text = report.Name;
        Explanation.Text = report.Source switch
        {
            CostSource.R2 => "Giá Standard sau hạn mức miễn phí chung. Dung lượng đỉnh 24 giờ gần nhất được tính theo phần tháng đã qua. Không bao gồm Infrequent Access.",
            CostSource.Bunny => "Tạm tính theo dung lượng hiện tại, phần tháng đã qua và lưu lượng tháng của Bunny. Chưa gồm phụ phí mã hóa, DRM và phụ đề.",
            CostSource.Vercel => "Các dòng BilledCost do Vercel trả về cho team đã chọn, gộp theo dịch vụ. Dữ liệu có thể cập nhật trễ.",
            _ => "CSCA Moly ước tính theo model và tính năng. Một số model qua router đang ghi giá 0. Cần đối chiếu hóa đơn API để biết số tiền thực trả."
        };
        Breakdown.ItemsSource = report.Lines;
        Breakdown.Visibility = report.Lines == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
