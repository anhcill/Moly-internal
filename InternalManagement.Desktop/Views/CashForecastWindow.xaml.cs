using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;
using static InternalManagement.Desktop.ViewModels.TodayCard;

namespace InternalManagement.Desktop.Views;

public partial class CashForecastWindow : Window
{
    private readonly DashboardViewModel _model;
    private readonly CancellationTokenSource _lifetime = new();
    private ApiClient.CashForecast? _data;

    public CashForecastWindow(DashboardViewModel model)
    {
        InitializeComponent();
        _model = model;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        Heading.Text = "Dự báo 30 ngày · " + model.ScopeTitle;
        Loaded += Refresh_Click;
        Closed += (_, _) => { _lifetime.Cancel(); _lifetime.Dispose(); };
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!Inputs.IsEnabled) return;
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands;
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        decimal? opening = null;
        if (!string.IsNullOrWhiteSpace(Opening.Text))
        {
            if (!decimal.TryParse(Opening.Text.Trim(), style, vi, out var amount))
            {
                Status.Text = "Số dư không hợp lệ. Kết quả cũ chưa thay đổi.";
                return;
            }
            opening = amount;
        }
        if (!decimal.TryParse(Threshold.Text.Trim(), style, vi, out var floor) || floor < 0)
        {
            Status.Text = "Nhập ngưỡng không âm. Kết quả cũ chưa thay đổi.";
            return;
        }
        Inputs.IsEnabled = false;
        Status.Text = "Đang cập nhật dự báo…";
        try
        {
            var token = _lifetime.Token;
            var data = await _model.ForecastAsync(floor, opening,
                Payday.SelectedDate is DateTime dt ? DateOnly.FromDateTime(dt) : null, token);
            if (token.IsCancellationRequested) return;
            RenderForecast(data);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Status.Text = (_data == null ? "Chưa tải được dự báo. " :
                $"Đang xem bản lúc {_data.GeneratedAtUtc.AddHours(7):dd/MM HH:mm}. ") + ex.Message;
        }
        finally { Inputs.IsEnabled = true; }
    }

    internal void RenderForecast(ApiClient.CashForecast data)
    {
        _data = data;
        Status.Text = $"Cập nhật {data.GeneratedAtUtc.AddHours(7):dd/MM/yyyy HH:mm} · Giờ Việt Nam";
        var last = data.Days[^1];
        static string Amount(decimal? n) => n.HasValue ? Money(n.Value) : "—";
        Metrics.ItemsSource = new ReviewMetric[]
        {
            new(data.ManualOpening ? "Số dư giả định" : "Số dư đầu kỳ", Amount(data.OpeningBalance), "\uE8C7", "Blue"),
            new("Chi đến hạn", Money(data.Days.Sum(d => d.Expense)), "\uE823", "Orange"),
            new("Thận trọng", Amount(last.Conservative), "\uE7BA", "Purple"),
            new("Dự kiến", Amount(last.Expected), "\uE73E", data.FirstBelow.HasValue ? "Red" : "Green")
        };
        Undated.Content = $"Chưa tính ({data.Unscheduled.Count})";
        var messages = data.Notices.ToList();
        if (data.OpeningBalance.HasValue)
        {
            messages.Add(data.FirstBelow is DateOnly day
                ? $"Dự kiến dưới {Money(data.Threshold)} từ {day:dd/MM}."
                : $"Dự kiến giữ được ngưỡng {Money(data.Threshold)}.");
            if (data.ConservativeBelow is DateOnly first)
                messages.Add($"Thận trọng dưới ngưỡng từ {first:dd/MM}.");
        }
        Warning.Text = string.Join(" ", messages);
        Warning.SetResourceReference(ForegroundProperty, data.FirstBelow.HasValue ? "PillRedTextBrush" : "TextDarkBrush");
        ApplyFilter();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (_data is not { } data) return;
        var days = data.Days.Where(d => Filter.SelectedIndex switch
        {
            1 => d.Items.Count > 0,
            2 => d.Expected < data.Threshold,
            3 => d.Expense > 0,
            _ => true
        }).ToList();
        Days.ItemsSource = days;
        Days.SelectedItem = days.FirstOrDefault(d => d.Date == data.FirstBelow)
            ?? days.FirstOrDefault(d => d.Items.Count > 0) ?? days.FirstOrDefault();
        if (Days.SelectedItem != null) Days.ScrollIntoView(Days.SelectedItem);
        ShowDetails();
    }

    private void Day_Changed(object sender, SelectionChangedEventArgs e)
    {
        Undated.IsChecked = false;
        ShowDetails();
    }

    private void Undated_Click(object sender, RoutedEventArgs e) => ShowDetails();

    private void ShowDetails()
    {
        var day = Days.SelectedItem as ApiClient.ForecastDay;
        var undated = Undated.IsChecked == true;
        DetailTitle.Text = undated ? "Cần xếp lịch" : day?.Date.ToString("dd/MM/yyyy") ?? "Chi tiết";
        Details.ItemsSource = undated ? _data?.Unscheduled : day?.Items;
    }
}
