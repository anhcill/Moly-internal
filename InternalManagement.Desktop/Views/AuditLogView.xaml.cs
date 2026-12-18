using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class AuditLogView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private bool _isInitializingFilters;
    private bool _hasLoadedOnce;

    public sealed record FilterOption(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    public sealed record AuditDiffRow(string FieldLabel, string OldValue, string NewValue);

    private static readonly Dictionary<string, string> FieldLabelMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BaseSalary"] = "Lương cơ bản",
        ["PartTimeUnitRate"] = "Đơn giá Part-time",
        ["FullName"] = "Họ và tên",
        ["Status"] = "Trạng thái",
        ["BankName"] = "Ngân hàng nhận lương",
        ["BankAccountNumber"] = "Số tài khoản",
        ["BankAccountHolder"] = "Chủ tài khoản",
        ["PaidAmount"] = "Số tiền đã đóng",
        ["PaymentStatus"] = "Trạng thái thanh toán",
        ["TuitionFee"] = "Học phí",
        ["DiscountAmount"] = "Giảm học phí",
        ["DebtDueDate"] = "Hạn đóng công nợ",
        ["Amount"] = "Số tiền",
        ["NetSalary"] = "Thực lĩnh",
        ["GrossSalary"] = "Tổng thu nhập",
        ["IsActive"] = "Đang hoạt động",
        ["Email"] = "Email",
        ["Phone"] = "Số điện thoại",
        ["RoleName"] = "Vai trò",
        ["Notes"] = "Ghi chú",
        ["BrandName"] = "Tên thương hiệu",
        ["IsEnabled"] = "Bật phân hệ"
    };

    public AuditLogView()
    {
        InitializeComponent();
        InitializeFilters();
    }

    public void Configure(ApiClient apiClient, Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _statusCallback = statusCallback;
    }

    public async Task EnsureLoadedAsync(bool force = false)
    {
        if (!force && _hasLoadedOnce) return;
        await LoadAuditLogsAsync();
    }

    public void SetAuditLogsForPreview(IReadOnlyList<ApiClient.AuditLogEntryItem> items)
    {
        AuditLogsDataGrid.ItemsSource = items;
        AuditSummaryText.Text = string.Format(
            CultureInfo.InvariantCulture,
            "Tổng cộng {0} bản ghi kiểm toán · Đang hiển thị {1} dòng mới nhất.",
            items.Count,
            items.Count);

        if (items.Count > 0)
        {
            AuditLogsDataGrid.SelectedIndex = 0;
            RenderDiffForEntry(items[0]);
        }
    }

    private void InitializeFilters()
    {
        _isInitializingFilters = true;
        try
        {
            EntityFilterCombo.ItemsSource = new[]
            {
                new FilterOption("Tất cả đối tượng", null),
                new FilterOption("Nhân sự (Employee)", "Employee"),
                new FilterOption("Phiếu lương (Payslip)", "Payslip"),
                new FilterOption("Kỳ lương (PayrollPeriod)", "PayrollPeriod"),
                new FilterOption("Điều chỉnh lương", "PayrollAdjustment"),
                new FilterOption("Giao dịch tài chính", "FinanceTransaction"),
                new FilterOption("Thanh toán giáo viên", "TeacherPayment"),
                new FilterOption("Lớp học CSCA", "CscaClass"),
                new FilterOption("Học viên CSCA", "CscaClassStudent"),
                new FilterOption("Tài khoản (User)", "User"),
                new FilterOption("Vai trò RBAC (Role)", "Role"),
                new FilterOption("Đơn hàng (SalesOrder)", "SalesOrder"),
                new FilterOption("Biến động kho", "InventoryMovement"),
                new FilterOption("Chi nhánh (Branch)", "Branch"),
                new FilterOption("Cài đặt công ty", "TenantSetting")
            };
            EntityFilterCombo.SelectedIndex = 0;

            ActionFilterCombo.ItemsSource = new[]
            {
                new FilterOption("Tất cả thao tác", null),
                new FilterOption("Tạo mới (Create)", "Create"),
                new FilterOption("Cập nhật (Update)", "Update"),
                new FilterOption("Xóa (Delete)", "Delete")
            };
            ActionFilterCombo.SelectedIndex = 0;
        }
        finally
        {
            _isInitializingFilters = false;
        }
    }

    private string? SelectedEntity => (EntityFilterCombo.SelectedItem as FilterOption)?.Value;
    private string? SelectedAction => (ActionFilterCombo.SelectedItem as FilterOption)?.Value;

    public async Task LoadAuditLogsAsync()
    {
        if (_apiClient is null) return;

        RefreshAuditButton.IsEnabled = false;
        try
        {
            var data = await _apiClient.GetAuditLogsAsync(
                entityName: SelectedEntity,
                action: SelectedAction,
                search: SearchBox.Text?.Trim(),
                pageIndex: 1,
                pageSize: 80);

            if (data is null)
            {
                var err = _apiClient.TakeLastApiError() ?? "Không thể tải nhật ký kiểm toán.";
                AuditSummaryText.Text = err;
                _statusCallback?.Invoke(err, true);
                return;
            }

            _hasLoadedOnce = true;
            var rows = data.Items?.ToArray() ?? Array.Empty<ApiClient.AuditLogEntryItem>();
            AuditLogsDataGrid.ItemsSource = rows;
            AuditSummaryText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Tổng cộng {0} bản ghi kiểm toán · Đang hiển thị {1} dòng mới nhất.",
                data.TotalCount,
                rows.Length);

            if (rows.Length > 0)
            {
                AuditLogsDataGrid.SelectedIndex = 0;
                RenderDiffForEntry(rows[0]);
            }
            else
            {
                DiffDataGrid.ItemsSource = Array.Empty<AuditDiffRow>();
                DiffCountText.Text = "0 trường thay đổi";
                DiffSubtitleText.Text = "Không có bản ghi kiểm toán phù hợp với bộ lọc hiện tại.";
            }
        }
        finally
        {
            RefreshAuditButton.IsEnabled = true;
        }
    }

    private void AuditLogsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AuditLogsDataGrid.SelectedItem is ApiClient.AuditLogEntryItem item)
            RenderDiffForEntry(item);
    }

    private void RenderDiffForEntry(ApiClient.AuditLogEntryItem item)
    {
        DiffTitleText.Text = $"{item.ActionLabel} · {item.EntityDisplayName} ({item.ShortEntityId})";
        DiffSubtitleText.Text = $"Thực hiện bởi {item.ActorDisplay} lúc {item.CreatedAtDisplay}" +
                                (!string.IsNullOrWhiteSpace(item.IpAddress) ? $" · IP: {item.IpAddress}" : string.Empty);

        var oldMap = ParseJsonObject(item.OldValues);
        var newMap = ParseJsonObject(item.NewValues);

        var keys = oldMap.Keys.Union(newMap.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = new List<AuditDiffRow>(keys.Count);
        foreach (var key in keys)
        {
            oldMap.TryGetValue(key, out var oldVal);
            newMap.TryGetValue(key, out var newVal);
            var label = FieldLabelMap.TryGetValue(key, out var vn) ? $"{vn} ({key})" : key;
            rows.Add(new AuditDiffRow(
                label,
                string.IsNullOrEmpty(oldVal) ? "—" : oldVal,
                string.IsNullOrEmpty(newVal) ? "—" : newVal));
        }

        DiffDataGrid.ItemsSource = rows;
        DiffCountText.Text = string.Format(CultureInfo.InvariantCulture, "{0} trường thay đổi", rows.Count);
    }

    private static Dictionary<string, string> ParseJsonObject(string? json)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return map;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                map[prop.Name] = FormatJsonValue(prop.Value);
            }
        }
        catch
        {
            map["Raw"] = json;
        }

        return map;
    }

    private static string FormatJsonValue(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => "—",
        JsonValueKind.True => "Có (true)",
        JsonValueKind.False => "Không (false)",
        JsonValueKind.String => el.GetString() ?? string.Empty,
        JsonValueKind.Number => el.TryGetDecimal(out var dec)
            ? (dec == Math.Truncate(dec)
                ? dec.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN"))
                : dec.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN")))
            : el.GetRawText(),
        _ => el.GetRawText()
    };

    private async void RefreshAudit_Click(object sender, RoutedEventArgs e)
    {
        await LoadAuditLogsAsync();
    }

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingFilters || !_hasLoadedOnce) return;
        await LoadAuditLogsAsync();
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await LoadAuditLogsAsync();
        }
    }

    private async void ExportAuditCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;

        ExportAuditCsvButton.IsEnabled = false;
        try
        {
            var bytes = await _apiClient.DownloadAuditLogsCsvAsync(SelectedEntity, SelectedAction, SearchBox.Text?.Trim());
            if (bytes is null || bytes.Length == 0)
            {
                _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Không thể xuất file CSV Audit Log.", true);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Lưu nhật ký kiểm toán (Audit Log CSV)",
                Filter = "CSV File (*.csv)|*.csv",
                FileName = $"MOLY-AuditLog-{DateTime.Now:yyyyMMdd-HHmm}.csv"
            };
            if (dialog.ShowDialog() == true)
            {
                await File.WriteAllBytesAsync(dialog.FileName, bytes);
                _statusCallback?.Invoke($"Đã xuất Audit Log ra {Path.GetFileName(dialog.FileName)}", false);
            }
        }
        finally
        {
            ExportAuditCsvButton.IsEnabled = true;
        }
    }
}
