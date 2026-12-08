using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class FinanceWorkspaceView
{
    private void PayoutHistoryFilter_Changed(object sender, RoutedEventArgs e) => ApplyPayoutHistoryFilter();

    private void ApplyPayoutHistoryFilter()
    {
        if (_report is null || TeacherPayoutHistoryGrid is null)
            return;

        var q = PayoutHistorySearchBox?.Text?.Trim() ?? string.Empty;
        if (PayoutHistorySearchPlaceholder is not null)
            PayoutHistorySearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = GetFilteredPayoutHistories(q);
        TeacherPayoutHistoryGrid.ItemsSource = filtered;
        if (TeacherPayoutHistoryEmptyText is not null)
            TeacherPayoutHistoryEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var payments = filtered.Where(x => !x.IsAdvance).ToList();
        var advances = filtered.Where(x => x.IsAdvance).ToList();
        var fullCount = payments.Count(x => x.IsFullyCleared);
        var partialCount = payments.Count - fullCount;
        var cashTotal = filtered.Sum(x => x.CashAmount);
        var advTotal = payments.Sum(x => x.AdvanceAppliedAmount);
        var proofCount = payments.Count(x => x.HasProof);
        var syncedCount = payments.Count(x => string.Equals(x.LmsSyncStatus, "Synced", StringComparison.OrdinalIgnoreCase));
        var failedCount = payments.Count(x => string.Equals(x.LmsSyncStatus, "Failed", StringComparison.OrdinalIgnoreCase));

        if (PayoutHistoryCountText is not null)
            PayoutHistoryCountText.Text = $"{filtered.Count} giao dịch";
        if (PayoutHistorySplitHintText is not null)
            PayoutHistorySplitHintText.Text = $"{fullCount} trả đủ · {partialCount} trả 1 phần · {advances.Count} tạm ứng";
        if (PayoutHistoryCashTotalText is not null)
            PayoutHistoryCashTotalText.Text = string.Format(Vi, "{0:N0} đ", cashTotal);
        if (PayoutHistoryAdvanceTotalText is not null)
            PayoutHistoryAdvanceTotalText.Text = string.Format(Vi, "{0:N0} đ", advTotal);
        if (PayoutHistoryProofAndSyncText is not null)
            PayoutHistoryProofAndSyncText.Text = $"{proofCount}/{payments.Count} bill · {syncedCount} đồng bộ";
        if (PayoutHistorySyncAlertText is not null)
        {
            PayoutHistorySyncAlertText.Text = failedCount > 0
                ? $"⚠ {failedCount} đợt cần bấm '↻ Đồng bộ Course'"
                : "Ảnh bill lưu Cloudinary · đồng bộ 2 chiều Course";
        }
    }

    private List<ApiClient.FinanceTeacherPayoutHistoryItem> GetFilteredPayoutHistories(string? searchText = null)
    {
        if (_report?.TeacherPaymentHistories is not { Count: > 0 } all)
            return [];

        IEnumerable<ApiClient.FinanceTeacherPayoutHistoryItem> query = all;

        var scopeTag = (PayoutHistoryScopeCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
        if (scopeTag == "SelectedMonth")
        {
            var monthStartUtc = new DateTime(FromMonth.Year, FromMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var monthEndUtc = monthStartUtc.AddMonths(1);
            query = query.Where(x => x.PaidAt >= monthStartUtc && x.PaidAt < monthEndUtc);
        }

        var statusTag = (PayoutHistoryStatusCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
        query = statusTag switch
        {
            "Paid" => query.Where(x => !x.IsAdvance && x.IsFullyCleared),
            "Partial" => query.Where(x => !x.IsAdvance && !x.IsFullyCleared),
            "Advance" => query.Where(x => x.IsAdvance),
            "HasProof" => query.Where(x => !x.IsAdvance && x.HasProof),
            "MissingProof" => query.Where(x => !x.IsAdvance && !x.HasProof),
            "SyncFailed" => query.Where(x => !x.IsAdvance && string.Equals(x.LmsSyncStatus, "Failed", StringComparison.OrdinalIgnoreCase)),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            query = query.Where(x =>
                x.TeacherName.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                x.ReceiptCode.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(x.TransferReference) && x.TransferReference.Contains(searchText, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(x.Description) && x.Description.Contains(searchText, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(x.PeriodLabel) && x.PeriodLabel.Contains(searchText, StringComparison.OrdinalIgnoreCase)));
        }

        return query.OrderByDescending(x => x.PaidAt).ToList();
    }

    private ApiClient.FinanceTeacherPayoutHistoryItem? SelectedPayoutHistory()
    {
        if (TeacherPayoutHistoryGrid?.SelectedItem is ApiClient.FinanceTeacherPayoutHistoryItem row)
            return row;
        ShowError("Hãy chọn một giao dịch trong bảng Lịch sử chuyển lương.");
        return null;
    }

    private void ViewPayoutProof_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedPayoutHistory();
        if (row is null) return;
        if (row.IsAdvance)
        {
            ShowError("Đây là giao dịch Tạm ứng nội bộ (không đính kèm bill chuyển lương).");
            return;
        }
        if (!row.HasProof)
        {
            ShowError("Giao dịch này chưa có ảnh bill chuyển khoản. Hãy bấm 'Up / Đổi ảnh bill' để bổ sung chứng từ Cloudinary.");
            return;
        }
        TeacherPayoutDialog.ShowProofViewer(DialogOwner, row);
    }

    private async void UploadPayoutProof_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedPayoutHistory();
        if (row is null || _working || _apiClient is null) return;
        if (row.IsAdvance)
        {
            ShowError("Chức năng đính kèm bill Cloudinary áp dụng cho đợt Chuyển lương.");
            return;
        }

        var picker = new OpenFileDialog
        {
            Title = $"Chọn ảnh bill chuyển khoản · {row.ReceiptCode} ({row.TeacherName})",
            Filter = "Ảnh & PDF chứng từ (*.jpg;*.jpeg;*.png;*.webp;*.gif;*.pdf)|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.pdf"
        };
        if (picker.ShowDialog(DialogOwner) != true) return;

        _working = true;
        WorkspaceTabs.IsEnabled = false;
        try
        {
            var uploaded = await _apiClient.UploadTeacherPaymentProofAsync(row.Id, picker.FileName);
            await LoadAsync(_apiClient);
            FinancialDataChanged?.Invoke(this, new RoutedEventArgs());
            MessageBox.Show(
                DialogOwner,
                $"Đã lưu chứng từ '{uploaded?.FileName ?? Path.GetFileName(picker.FileName)}' lên Cloudinary.\nTrạng thái đồng bộ Course: {uploaded?.LmsSyncStatus ?? "OK"}",
                "Đã đính kèm ảnh bill",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { _working = false; WorkspaceTabs.IsEnabled = true; }
    }

    private void PrintPayoutVoucher_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedPayoutHistory();
        if (row is null) return;
        OpenPayoutVoucherPreview(row);
    }

    private void OpenPayoutVoucherPreview(ApiClient.FinanceTeacherPayoutHistoryItem payout)
    {
        try
        {
            var html = FinanceReportExporter.BuildTeacherPayoutVoucherHtml(
                payout,
                _report?.TeacherSessionDetails);
            var folder = Path.Combine(Path.GetTempPath(), "MolyInternal", "Payslips");
            Directory.CreateDirectory(folder);
            var safeCode = string.Concat(payout.ReceiptCode.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
            var filePath = Path.Combine(folder, $"PhieuChuyenLuong_{safeCode}_{DateTime.Now:HHmmss}.html");
            File.WriteAllText(filePath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError($"Không thể tạo phiếu xác nhận chuyển lương: {ex.Message}");
        }
    }

    private async void ExportPayoutHistoryExcel_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null)
        {
            ShowError("Chưa có dữ liệu lịch sử chuyển lương để xuất.");
            return;
        }

        try
        {
            var histories = GetFilteredPayoutHistories(PayoutHistorySearchBox?.Text?.Trim());
            if (histories.Count == 0)
            {
                ShowError("Không có giao dịch chuyển lương nào trong bộ lọc hiện tại.");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Xuất sổ lịch sử chuyển lương giáo viên (Excel)",
                Filter = "Báo cáo Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"LichSuChuyenLuong_{FromMonth:yyyy-MM}.xlsx"
            };
            if (dialog.ShowDialog(DialogOwner) != true)
                return;

            var bytes = FinanceExcelExporter.BuildTeacherPayoutHistoryWorkbook(
                histories,
                _report.TeacherCosts,
                _report.TeacherSessionDetails);
            await File.WriteAllBytesAsync(dialog.FileName, bytes);

            if (MessageBox.Show(
                    DialogOwner,
                    $"Đã xuất sổ Excel 3 sheet thành công:\n{dialog.FileName}\n\nBạn có muốn mở tệp Excel ngay không?",
                    "Xuất Excel thành công",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            }
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void RetryPayoutLmsSync_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedPayoutHistory();
        if (row is null || _working || _apiClient is null) return;
        if (row.IsAdvance)
        {
            ShowError("Phiếu Tạm ứng được theo dõi nội bộ và tự động cấn trừ vào đợt Chuyển lương khi đồng bộ Course.");
            return;
        }

        _working = true;
        WorkspaceTabs.IsEnabled = false;
        try
        {
            await _apiClient.RetryTeacherPaymentLmsSyncAsync(row.Id);
            await LoadAsync(_apiClient);
            MessageBox.Show(
                DialogOwner,
                $"Đã đồng bộ thành công đợt chi {row.ReceiptCode} ({row.TeacherName}) sang Website CSCA Course.",
                "Đồng bộ thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { _working = false; WorkspaceTabs.IsEnabled = true; }
    }

    private void TeacherPayoutHistoryGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TeacherPayoutHistoryGrid?.SelectedItem is not ApiClient.FinanceTeacherPayoutHistoryItem row)
            return;

        if (row.IsAdvance)
        {
            var advInfo =
                $"Mã phiếu tạm ứng: {row.ReceiptCode} · Kỳ: {row.PeriodLabel}\n" +
                $"Giáo viên: {row.TeacherName}\n" +
                $"Ngày ứng: {row.PaidAtDisplay} · Người lập: {row.ActorDisplay}\n\n" +
                $"• Số tiền đã chuyển ứng: {row.CashAmount:N0} đ\n" +
                $"• Đã tự động cấn trừ vào lương dạy: {row.AdvanceAppliedAmount:N0} đ\n" +
                $"• Số ứng còn dư chưa cấn: {row.RemainingAfterThis:N0} đ ({row.StatusLabel})\n" +
                $"• Ghi chú: {row.Description}";
            MessageBox.Show(DialogOwner, advInfo, "Chi tiết phiếu tạm ứng giáo viên", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var info =
            $"Mã phiếu: {row.ReceiptCode} · Loại: {row.PayoutTypeLabel} · Kỳ: {row.PeriodLabel}\n" +
            $"Giáo viên: {row.TeacherName}\n" +
            $"Ngày chuyển: {row.PaidAtDisplay} · Người chi: {row.ActorDisplay}\n\n" +
            $"• Công buổi dạy: {row.GrossEarnedAmount:N0} đ\n" +
            $"• Thưởng / Khấu trừ: +{row.BonusAmount:N0} đ / -{row.DeductionAmount:N0} đ\n" +
            $"• Tổng lương ròng: {row.NetPayableAmount:N0} đ\n" +
            $"• Đã chi trước đợt này: {row.SettledBeforeThis:N0} đ\n" +
            $"• Cấn ứng đợt này: {row.AdvanceAppliedAmount:N0} đ\n" +
            $"• Tiền mặt thực chuyển: {row.CashAmount:N0} đ\n" +
            $"• Còn nợ sau đợt này: {row.RemainingAfterThis:N0} đ ({row.StatusLabel})\n" +
            $"• Phương thức / Mã GD: {row.MethodAndRefDisplay}\n" +
            $"• Ngân hàng: {row.BankSummaryDisplay}\n" +
            $"• Chứng từ bill: {row.ProofStatusDisplay}\n" +
            $"• Đồng bộ Course: {row.LmsSyncStatusDisplay}" +
            (string.IsNullOrWhiteSpace(row.LmsSyncError) ? string.Empty : $" ({row.LmsSyncError})") +
            $"\n• Ghi chú: {row.Description}";

        if (row.HasProof)
        {
            if (MessageBox.Show(DialogOwner, info + "\n\nBạn có muốn mở xem ảnh bill chuyển khoản ngay không?", "Chi tiết đợt chuyển lương", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                TeacherPayoutDialog.ShowProofViewer(DialogOwner, row);
        }
        else
        {
            MessageBox.Show(DialogOwner, info, "Chi tiết đợt chuyển lương", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
