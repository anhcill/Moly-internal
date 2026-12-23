using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop.Views;

public partial class SyncReviewWindow : Window
{
    private readonly ApiClient _api;
    private readonly CancellationTokenSource _stop = new();
    private ApiClient.SyncReview? _review;
    public SyncReviewWindow(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += Load_Click;
        Closed += (_, _) => _stop.Cancel();
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!Reload.IsEnabled) return;
        Reload.IsEnabled = false;
        try { Render(await _api.GetSyncReviewAsync(_stop.Token)); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Freshness.Text = _review == null ? "Chưa tải được báo cáo" : "Đang hiển thị dữ liệu lần tải trước";
            Foot.Text = ex.Message;
        }
        finally { Reload.IsEnabled = true; }
    }

    internal void Render(ApiClient.SyncReview data)
    {
        _review = data;
        var bank = data.BankTotal > 0 ? $"{100m * data.BankMatched / data.BankTotal:N1}%" : "Chưa có";
        Metrics.ItemsSource = new ReviewMetric[]
        {
            new("Lỗi chưa xử lý", data.Unresolved.ToString("N0"), "\uE7BA", data.Unresolved > 0 ? "Red" : "Green"),
            new("Khớp ngân hàng", bank, "\uE8C7", "Blue"),
            new("Chưa phân loại", data.Unclassified.ToString("N0"), "\uE823", "Orange"),
            new("Lệch đối soát", data.Exceptions.ToString("N0"), "\uE9D2", data.Exceptions > 0 ? "Red" : "Green")
        };
        Freshness.Text = data.LastSync is DateTime last ? $"Lần đồng bộ thành công gần nhất   {last.AddHours(7):HH:mm · dd/MM/yyyy}"
            : "Chưa có lần đồng bộ thành công";
        Queue.Text = data.Pending == 0 ? "Đã cập nhật hết báo cáo" :
            $"{data.Pending:N0} đang chờ  ·  Lâu nhất {TimeSpan.FromSeconds(data.LagSeconds ?? 0).TotalMinutes:N1} phút";
        ProgressText.Text = $"Đã khớp {data.Reviewed - data.Exceptions:N0}/{data.Reviewed:N0} khoản thu hoàn   •   Đã ghép {data.BankMatched:N0}/{data.BankTotal:N0} giao dịch ngân hàng   •   {data.ReportsProcessed:N0} lần cập nhật sổ";
        Progress.Value = data.Reviewed == 0 ? 0 : 100d * (data.Reviewed - data.Exceptions) / data.Reviewed;
        Filter.ItemsSource = new[] { "Tất cả nguồn" }.Concat(data.Rows.Select(r => r.Source).Distinct()).ToList();
        Filter.SelectedIndex = 0;
        Foot.Text = $"Dữ liệu lúc {data.GeneratedAt.AddHours(7):HH:mm · dd/MM/yyyy}   /   Chênh lệch bằng số đã ghi trừ số tại nguồn.";
        ShowRows();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ShowRows();
    private void ShowRows()
    {
        if (_review == null) return;
        var rows = _review.Rows.Where(x => Filter.SelectedIndex <= 0 || x.Source == Filter.SelectedItem as string).ToList();
        Discrepancies.ItemsSource = rows;
        Discrepancies.SelectedIndex = rows.Count > 0 ? 0 : -1;
        Heading.Text = $"Khoản cần kiểm tra  ·  {rows.Count:N0}";
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _review.Reviewed == 0 ? "Chưa có khoản thu hoàn để đối chiếu." : "Không phát hiện chênh lệch.";
    }
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Discrepancies.SelectedItem is not ApiClient.SyncGap gap) { Foot.Text = "Chọn một dòng để sao chép mã."; return; }
        try { Clipboard.SetText(gap.Id.ToString()); Foot.Text = $"Đã sao chép mã {gap.Id}"; }
        catch (System.Runtime.InteropServices.COMException) { Foot.Text = gap.Id.ToString(); }
    }
}
