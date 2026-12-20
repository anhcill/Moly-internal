using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using InternalManagement.Desktop.Services;
using static InternalManagement.Desktop.Services.ServiceStat;

namespace InternalManagement.Desktop.Views;

public partial class ServerCenterView : UserControl
{
    private readonly RailwayReader _reader = new();
    private readonly ServerCenterCacheStore _cache = new();
    private readonly Dictionary<string, CachedMetricHistory> _histories = new(StringComparer.Ordinal);
    private CancellationTokenSource? _load, _history;
    private RailwayReport? _report;
    private bool _loadedFromCache;
    private bool _suppressFilterEvents;

    internal void SetBackupAccess(bool allowed, Guid actor = default)
    {
        Operations.SetAccess(allowed, actor);
        var enabled = allowed && actor != Guid.Empty;
        Providers.SetActor(enabled ? actor : Guid.Empty);
        if (!enabled) ServerTabs.SelectedIndex = 0;
        ProvidersTab.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public ServerCenterView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                OnViewShown();
            }
            else
            {
                // Chỉ dừng tiến trình CLI đang chạy nền; GIỮ NGUYÊN snapshot trong RAM & đĩa để mở lại tức thì.
                _load?.Cancel();
                _history?.Cancel();
            }
        };
    }

    private void OnViewShown()
    {
        if (_report is not null)
        {
            Operations.Bind(_report, ServicesGrid.SelectedItem as ServiceStat);
            UpdateSyncStatusHeader(isSyncing: _load is not null);
            return;
        }

        var cached = _cache.Load();
        if (cached?.Report is not null)
        {
            _histories.Clear();
            if (cached.Histories is not null)
            {
                foreach (var kv in cached.Histories)
                {
                    _histories[kv.Key] = kv.Value;
                }
            }

            _loadedFromCache = true;
            ApplyReport(cached.Report, preferredProjectId: cached.SelectedProjectId);
            UpdateSyncStatusHeader(isSyncing: false);
            return;
        }

        // Chưa có bản lưu cục bộ nào: hiển thị trạng thái sẵn sàng thay vì tự chạy CLI nặng làm treo màn hình.
        EmptyCacheBanner.Visibility = Visibility.Visible;
        TelemetryCard.Visibility = Visibility.Collapsed;
        SetSyncBadge("Chưa đồng bộ", "PillSlateBgBrush", "PillSlateTextBrush", "#94A3B8");
        Status.Text = "Chưa có dữ liệu lưu cục bộ · Nhấn «Đồng bộ hóa» để đọc trạng thái dịch vụ và chi phí từ Railway CLI.";
        SetNotice(null);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => SyncFromRailwayAsync();

    private void CancelSync_Click(object sender, RoutedEventArgs e)
    {
        _load?.Cancel();
    }

    private async void SyncFromRailwayAsync()
    {
        if (!IsVisible) return;
        _load?.Cancel();
        using var request = _load = new CancellationTokenSource();
        Busy.Visibility = Visibility.Visible;
        CancelSyncButton.Visibility = Visibility.Visible;
        SyncButton.IsEnabled = false;
        SyncButtonLabel.Text = "Đang đồng bộ…";
        EmptyCacheBanner.Visibility = Visibility.Collapsed;
        SetNotice(null);
        SetSyncBadge("Đang đồng bộ Railway…", "PillOrangeBgBrush", "PillOrangeTextBrush", "#F59E0B");
        Status.Text = "Đang kết nối Railway CLI…";

        try
        {
            var initial = _report == null;
            var report = await _reader.Load(request.Token, new Progress<(string Message, ServiceStat[] Rows, ProjectCost Cost)>(s =>
            {
                if (_load != request || request.IsCancellationRequested) return;
                Status.Text = $"{s.Message}…";
                if (!initial) return;
                _report = new([.. _report?.Rows ?? [], .. s.Rows], [.. _report?.Costs ?? [], s.Cost], [], DateTime.Now);
                Render();
            }));

            if (request.IsCancellationRequested) return;

            _loadedFromCache = false;
            var selection = Project.SelectedValue as string;
            ApplyReport(report, preferredProjectId: selection);

            var activeProjectId = Project.SelectedValue as string;
            _cache.Save(report, activeProjectId, _histories);

            UpdateSyncStatusHeader(isSyncing: false);
            SetNotice(report.Issues.Length > 0
                ? "Thiếu dữ liệu từ: " + string.Join(", ", report.Issues)
                : null);
        }
        catch (OperationCanceledException)
        {
            if (_report is not null)
            {
                UpdateSyncStatusHeader(isSyncing: false);
            }
            else
            {
                EmptyCacheBanner.Visibility = Visibility.Visible;
                SetSyncBadge("Đã hủy đồng bộ", "PillSlateBgBrush", "PillSlateTextBrush", "#94A3B8");
                Status.Text = "Đã hủy đồng bộ. Nhấn «Đồng bộ hóa» để thử lại.";
            }
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                if (_report is not null)
                {
                    SetSyncBadge("Giữ dữ liệu cũ", "PillOrangeBgBrush", "PillOrangeTextBrush", "#F59E0B");
                    Status.Text = $"Đồng bộ thất bại — đang giữ bản lưu cục bộ từ {_report.Time:HH:mm dd/MM/yyyy}";
                }
                else
                {
                    EmptyCacheBanner.Visibility = Visibility.Visible;
                    SetSyncBadge("Chưa kết nối", "PillRedBgBrush", "PillRedTextBrush", "#EF4444");
                    Status.Text = "Chưa kết nối được Railway CLI";
                }

                SetNotice(ex is FileNotFoundException
                    ? "Chưa tìm thấy Railway CLI. Cài đặt bằng npm (@railway/cli) và chạy railway login trên máy này."
                    : "Không tải được dữ liệu mới. Kiểm tra mạng, phiên railway login, quyền xem dự án rồi nhấn «Đồng bộ hóa».");
            }
        }
        finally
        {
            if (_load == request)
            {
                _load = null;
                Busy.Visibility = Visibility.Collapsed;
                CancelSyncButton.Visibility = Visibility.Collapsed;
                SyncButton.IsEnabled = true;
                SyncButtonLabel.Text = "Đồng bộ hóa";
            }
        }
    }

    private void ApplyReport(RailwayReport report, string? preferredProjectId)
    {
        _suppressFilterEvents = true;
        try
        {
            _report = null;
            Project.ItemsSource = report.Costs.Select(p => new { p.Id, p.Name })
                .Prepend(new { Id = "", Name = "Tất cả dự án" })
                .ToArray();
            Project.SelectedValue = !string.IsNullOrEmpty(preferredProjectId)
                && report.Costs.Any(p => p.Id == preferredProjectId)
                ? preferredProjectId
                : "";
            _report = report;
        }
        finally
        {
            _suppressFilterEvents = false;
        }

        EmptyCacheBanner.Visibility = Visibility.Collapsed;
        TelemetryCard.Visibility = Visibility.Visible;
        Render();
    }

    private void UpdateSyncStatusHeader(bool isSyncing)
    {
        if (isSyncing || _report is null) return;
        var age = FormatRelativeAge(_report.Time);
        if (_loadedFromCache)
        {
            SetSyncBadge("Dữ liệu lưu cục bộ", "PillBlueBgBrush", "PillBlueTextBrush", "#38BDF8");
            Status.Text = $"{_report.Costs.Length} dự án · {_report.Rows.Length} dịch vụ · Đồng bộ lần cuối {_report.Time:HH:mm dd/MM/yyyy} ({age}) · Nhấn «Đồng bộ hóa» để cập nhật.";
        }
        else
        {
            SetSyncBadge("Đã đồng bộ trực tiếp", "PillGreenBgBrush", "PillGreenTextBrush", "#10B981");
            Status.Text = $"{_report.Costs.Length} dự án · {_report.Rows.Length} dịch vụ · Đã lưu cục bộ lúc {_report.Time:HH:mm:ss dd/MM/yyyy}.";
        }
    }

    private void SetSyncBadge(string label, string bgKey, string fgKey, string dotHex)
    {
        SyncModeText.Text = label;
        SyncModeBadge.SetResourceReference(Border.BackgroundProperty, bgKey);
        SyncModeText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        SyncModeDot.Fill = (Brush)new BrushConverter().ConvertFromString(dotHex)!;
    }

    private void SetNotice(string? text)
    {
        Notice.Text = text ?? "";
        NoticeBanner.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string FormatRelativeAge(DateTime timestamp)
    {
        var elapsed = DateTime.Now - timestamp;
        if (elapsed.TotalSeconds < 60) return "vừa xong";
        if (elapsed.TotalMinutes < 60) return $"{(int)elapsed.TotalMinutes} phút trước";
        if (elapsed.TotalHours < 24) return $"{(int)elapsed.TotalHours} giờ trước";
        return $"{(int)elapsed.TotalDays} ngày trước";
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressFilterEvents || _report == null) return;
        if (sender == Project)
        {
            _cache.Save(_report, Project.SelectedValue as string, _histories);
        }
        Render();
    }

    private void ServiceSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressFilterEvents && _report != null) Render();
    }

    private void StateFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (!_suppressFilterEvents && _report != null && IsInitialized) Render();
    }

    private void Render()
    {
        if (_report == null) return;
        var id = Project.SelectedValue as string;
        var rows = _report.Rows.Where(x => string.IsNullOrEmpty(id) || x.ProjectId == id).ToArray();
        var costs = _report.Costs.Where(x => string.IsNullOrEmpty(id) || x.Id == id).ToArray();

        var searchTerm = ServiceSearchBox?.Text?.Trim() ?? "";
        var shown = rows.Where(x =>
        {
            if (Warnings.IsChecked == true && !x.Warning) return false;
            if (FilterRunningRadio?.IsChecked == true && x.State is not ("SUCCESS" or "CRON")) return false;
            if (FilterSleepingRadio?.IsChecked == true && !string.Equals(x.State, "SLEEPING", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(searchTerm)
                && !x.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                && !x.Project.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                && !x.Env.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                && !x.Label.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }).ToArray();

        var selected = ServicesGrid.SelectedItem as ServiceStat;
        ServicesGrid.ItemsSource = shown;
        ServicesGrid.SelectedItem = shown.FirstOrDefault(x => x.Id == selected?.Id && x.EnvId == selected.EnvId)
            ?? shown.FirstOrDefault(x => x.Requests > 0)
            ?? shown.FirstOrDefault();

        ServicesCountText.Text = shown.Length == rows.Length
            ? $"{rows.Length} dịch vụ"
            : $"{shown.Length}/{rows.Length} dịch vụ";
        Operations.Bind(_report, ServicesGrid.SelectedItem as ServiceStat);
        Empty.Text = shown.Length == 0 ? "Không có dịch vụ phù hợp bộ lọc hiện tại." : "";
        Empty.Visibility = shown.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        CostsGrid.ItemsSource = costs;
        if (costs.Length > 0) CostsGrid.SelectedIndex = 0;

        var totalCurrent = costs.Where(c => c.Current.HasValue).Sum(c => c.Current!.Value);
        var totalForecast = costs.Where(c => c.Forecast.HasValue).Sum(c => c.Forecast!.Value);
        CostSummaryBadgeText.Text = costs.Any(c => c.Current.HasValue)
            ? $"Kỳ này: ${totalCurrent:N2} USD" + (totalForecast > 0 ? $"  ·  Dự báo: ${totalForecast:N2}" : "")
            : "Chưa có số liệu chi phí";

        var warningCount = rows.Count(x => x.Warning);
        var sleepingCount = rows.Count(x => string.Equals(x.State, "SLEEPING", StringComparison.OrdinalIgnoreCase));
        var runningCount = rows.Count(x => x.State is "SUCCESS" or "CRON");

        Cards.Children.Clear();
        AddKpiCard(
            "DỊCH VỤ HẠ TẦNG",
            rows.Length.ToString(CultureInfo.InvariantCulture),
            warningCount > 0
                ? $"{warningCount} cảnh báo · {runningCount} chạy · {sleepingCount} ngủ"
                : $"{runningCount} đang chạy · {sleepingCount} đang ngủ",
            "\uE968",
            warningCount > 0 ? "#F59E0B" : "#10B981",
            warningCount > 0 ? "SurfaceWarningBgBrush" : "SurfaceSuccessBgBrush");

        AddKpiCard(
            "TỔNG CPU ĐANG DÙNG",
            Sum(rows.Select(x => x.Cpu), "0.####"),
            "vCPU tại thời điểm đồng bộ",
            "\uE950",
            "#38BDF8",
            "SurfaceInfoBgBrush");

        AddKpiCard(
            "TỔNG BỘ NHỚ RAM",
            Sum(rows.Select(x => x.Ram), "N1"),
            "MB RAM phân bổ thực tế",
            "\uE964",
            "#A78BFA",
            "SurfaceAccentBgBrush");

        AddKpiCard(
            "CHI PHÍ KỲ HIỆN TẠI",
            costs.Any(c => c.Current.HasValue) ? $"${Sum(costs.Select(x => x.Current), "N3")}" : "—",
            totalForecast > 0 ? $"USD · Dự báo cuối kỳ ~${totalForecast:N2}" : "USD · mọi môi trường",
            "\uE8C7",
            "#10B981",
            "SurfaceSuccessBgBrush");
    }

    private static string Sum(IEnumerable<double?> items, string format)
    {
        var values = items.ToArray();
        if (!values.Any(v => v.HasValue)) return "—";
        return values.Sum().GetValueOrDefault().ToString(format, CultureInfo.CurrentCulture) + (values.Contains(null) ? " *" : "");
    }

    private void AddKpiCard(string title, string value, string caption, string glyph, string accentHex, string iconBgKey)
    {
        var accentBrush = (Brush)new BrushConverter().ConvertFromString(accentHex)!;

        var topAccent = new Border
        {
            Height = 3,
            Background = accentBrush,
            CornerRadius = new CornerRadius(11, 11, 0, 0)
        };

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelBlock = new TextBlock
        {
            Text = title,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        var iconBadge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Child = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Text = glyph,
                FontSize = 13.5,
                Foreground = accentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        iconBadge.SetResourceReference(Border.BackgroundProperty, iconBgKey);
        Grid.SetColumn(iconBadge, 1);

        headerGrid.Children.Add(labelBlock);
        headerGrid.Children.Add(iconBadge);

        var valueBlock = new TextBlock
        {
            Text = value,
            FontSize = 23,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 6, 0, 4)
        };
        valueBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");

        var captionBlock = new TextBlock
        {
            Text = caption,
            Style = (Style)FindResource("Muted"),
            FontSize = 11.5
        };

        var body = new StackPanel { Margin = new Thickness(15, 11, 15, 13) };
        body.Children.Add(headerGrid);
        body.Children.Add(valueBlock);
        body.Children.Add(captionBlock);

        var container = new StackPanel();
        container.Children.Add(topAccent);
        container.Children.Add(body);

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(5, 0, 5, 12),
            Child = container,
            ToolTip = "* Tổng một phần do thiếu số liệu từ một số dịch vụ. Dấu — nghĩa là chưa có số liệu."
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        Cards.Children.Add(card);
    }

    private void Detail_Changed(object sender, RoutedEventArgs e)
    {
        _history?.Cancel();
        if (Plots == null) return;

        var row = ServicesGrid.SelectedItem as ServiceStat;
        Operations?.Bind(_report, row);
        Plots.Children.Clear();
        Details.Text = Title.Text = ChartTimestamp.Text = "";

        if (!IsVisible || row is null || WindowPicker.SelectedIndex < 0)
        {
            FetchChartButton.IsEnabled = false;
            return;
        }

        FetchChartButton.IsEnabled = true;
        var window = CurrentWindowKey();
        Title.Text = $"{row.Name}   ·   {row.Location}   ·   {row.Region}";
        Details.Text = $"{row.Limits}   •   Ổ đĩa {row.Storage}   •   1 giờ qua: {row.Detail}";

        var cacheKey = ServerCenterCacheStore.HistoryKey(row, window);
        if (_histories.TryGetValue(cacheKey, out var cached))
        {
            ChartTimestamp.Text = $"Biểu đồ lưu lúc {cached.FetchedAt:HH:mm dd/MM}";
            RenderCharts(cached.Series);
        }
        else
        {
            ChartTimestamp.Text = "Chưa tải biểu đồ khung này";
            RenderChartPlaceholder($"Chưa có dữ liệu biểu đồ khung {window} trong bộ nhớ cục bộ — nhấn «Tải biểu đồ» khi cần xem xu hướng.");
        }
    }

    private async void FetchChart_Click(object sender, RoutedEventArgs e)
    {
        _history?.Cancel();
        if (!IsVisible || ServicesGrid.SelectedItem is not ServiceStat row || WindowPicker.SelectedIndex < 0) return;

        using var request = _history = new CancellationTokenSource();
        var window = CurrentWindowKey();
        FetchChartButton.IsEnabled = false;
        ChartTimestamp.Text = $"Đang tải biểu đồ {window} từ Railway…";
        Plots.Children.Clear();
        RenderChartPlaceholder($"Đang đọc chuỗi chỉ số ({window}) cho {row.Name}…");

        try
        {
            var series = await _reader.History(row, window, request.Token);
            if (request.IsCancellationRequested) return;

            var fetchedAt = DateTime.Now;
            var cacheKey = ServerCenterCacheStore.HistoryKey(row, window);
            _histories[cacheKey] = new CachedMetricHistory(series, fetchedAt);
            if (_report is not null)
            {
                _cache.Save(_report, Project.SelectedValue as string, _histories);
            }

            ChartTimestamp.Text = $"Cập nhật biểu đồ lúc {fetchedAt:HH:mm:ss}";
            RenderCharts(series);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                ChartTimestamp.Text = "Không tải được biểu đồ";
                RenderChartPlaceholder("Không đọc được chuỗi chỉ số từ Railway CLI. Kiểm tra kết nối rồi nhấn «Tải biểu đồ» lại.");
            }
        }
        finally
        {
            if (_history == request)
            {
                _history = null;
                FetchChartButton.IsEnabled = ServicesGrid.SelectedItem is ServiceStat;
            }
        }
    }

    private string CurrentWindowKey() => WindowPicker.SelectedIndex switch
    {
        1 => "6h",
        2 => "1d",
        3 => "7d",
        _ => "1h"
    };

    private void RenderChartPlaceholder(string message)
    {
        Plots.Children.Clear();
        Plots.Columns = 1;
        var box = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(4, 0, 4, 0),
            Child = new TextBlock
            {
                Text = message,
                Style = (Style)FindResource("Muted"),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        box.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");
        Plots.Children.Add(box);
    }

    private void RenderCharts(double[][] series)
    {
        Plots.Children.Clear();
        Plots.Columns = 4;
        string[] names = ["CPU · vCPU", "RAM · MB", "Mạng vào · MB", "Mạng ra · MB"];
        Color[] colors =
        [
            Color.FromRgb(56, 189, 248),
            Color.FromRgb(167, 139, 250),
            Color.FromRgb(16, 185, 129),
            Color.FromRgb(245, 158, 11)
        ];

        for (var i = 0; i < 4; i++)
        {
            var data = i < series.Length ? series[i] : [];
            var max = data.DefaultIfEmpty().Max();
            var stroke = new SolidColorBrush(colors[i]);
            var fill = new SolidColorBrush(Color.FromArgb(42, colors[i].R, colors[i].G, colors[i].B));

            var canvas = new Canvas { Width = 180, Height = 56, ClipToBounds = true };

            // Subtle horizontal reference gridlines
            for (var lineIdx = 1; lineIdx <= 2; lineIdx++)
            {
                var y = 56d * lineIdx / 3d;
                var gridLine = new Line
                {
                    X1 = 0,
                    X2 = 180,
                    Y1 = y,
                    Y2 = y,
                    Stroke = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
                    StrokeThickness = 0.7,
                    StrokeDashArray = [2, 3]
                };
                canvas.Children.Add(gridLine);
            }

            if (data.Length > 0)
            {
                var polyline = new Polyline { Stroke = stroke, StrokeThickness = 1.9, StrokeLineJoin = PenLineJoin.Round };
                var area = new Polygon { Fill = fill };
                area.Points.Add(new Point(0, 54));
                for (var j = 0; j < data.Length; j++)
                {
                    var x = 180d * j / Math.Max(1, data.Length - 1);
                    var y = 52 - 46 * data[j] / Math.Max(1e-12, max);
                    polyline.Points.Add(new Point(x, y));
                    area.Points.Add(new Point(x, y));
                }
                area.Points.Add(new Point(180, 54));
                canvas.Children.Add(area);
                canvas.Children.Add(polyline);
            }

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var latestLabel = new TextBlock
            {
                Text = data.Length == 0 ? "—" : Fmt(data[^1]),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = stroke,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(latestLabel, Dock.Right);
            header.Children.Add(latestLabel);
            header.Children.Add(new TextBlock
            {
                Text = names[i],
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            var panel = new StackPanel();
            panel.Children.Add(header);
            panel.Children.Add(new Viewbox { Child = canvas, Stretch = Stretch.Fill, Height = 58 });
            panel.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Muted"),
                FontSize = 11,
                Margin = new Thickness(0, 5, 0, 0),
                Text = data.Length == 0 ? "Chưa có dữ liệu" : $"Đỉnh {Fmt(max)}  ·  TB {Fmt(data.Average())}"
            });

            var miniCard = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(4, 0, 4, 0),
                Child = panel
            };
            miniCard.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            miniCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

            Plots.Children.Add(miniCard);
        }
    }
}
