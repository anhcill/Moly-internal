using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class HrRequestsAndContractsView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private List<ApiClient.EmployeeItem> _employees = [];
    private bool _hasLoadedOnce;

    public HrRequestsAndContractsView()
    {
        InitializeComponent();
    }

    public void Configure(ApiClient apiClient, Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _statusCallback = statusCallback;
    }

    public async Task EnsureLoadedAsync(bool force = false)
    {
        if (!force && _hasLoadedOnce) return;
        await LoadAllAsync();
    }

    public async Task LoadAllAsync()
    {
        if (_apiClient is null) return;

        var empTask = _apiClient.GetEmployeesAsync(pageSize: 200);
        var leavesTask = _apiClient.GetLeaveRequestsAsync();
        var otTask = _apiClient.GetOvertimeRequestsAsync();
        var contractsTask = _apiClient.GetEmployeeContractsAsync();

        await Task.WhenAll(empTask, leavesTask, otTask, contractsTask);

        _employees = empTask.Result?.Items?.ToList() ?? [];
        var leaves = leavesTask.Result ?? [];
        var otList = otTask.Result ?? [];
        var contracts = contractsTask.Result ?? [];

        if (leavesTask.Result is null && otTask.Result is null && contractsTask.Result is null)
        {
            var err = _apiClient.TakeLastApiError();
            if (!string.IsNullOrWhiteSpace(err))
                _statusCallback?.Invoke(err, true);
        }
        else
        {
            _hasLoadedOnce = true;
        }

        BindData(leaves, otList, contracts);
    }

    public void SetPreviewData(
        IReadOnlyList<ApiClient.LeaveRequestItem> leaves,
        IReadOnlyList<ApiClient.OvertimeRequestItem> otList,
        IReadOnlyList<ApiClient.EmployeeContractItem> contracts,
        int subTabIndex = 0)
    {
        BindData(leaves, otList, contracts);
        HrSubTabs.SelectedIndex = Math.Clamp(subTabIndex, 0, 2);
    }

    private void BindData(
        IReadOnlyList<ApiClient.LeaveRequestItem> leaves,
        IReadOnlyList<ApiClient.OvertimeRequestItem> otList,
        IReadOnlyList<ApiClient.EmployeeContractItem> contracts)
    {
        LeavesDataGrid.ItemsSource = leaves;
        OvertimeDataGrid.ItemsSource = otList;
        ContractsDataGrid.ItemsSource = contracts;

        KpiPendingLeavesText.Text = leaves.Count(x => x.Status == "Pending").ToString(CultureInfo.InvariantCulture);
        KpiPendingOtText.Text = otList.Count(x => x.Status == "Pending").ToString(CultureInfo.InvariantCulture);
        KpiActiveContractsText.Text = contracts.Count(x => x.Status == "Active").ToString(CultureInfo.InvariantCulture);
        KpiExpiringContractsText.Text = contracts.Count(x => x.IsExpiringSoon).ToString(CultureInfo.InvariantCulture);
    }

    private PromptOption[] BuildEmployeeOptions() =>
        _employees.Select(e => new PromptOption(e.Id.ToString("D"), $"{e.EmployeeCode} — {e.FullName}")).ToArray();

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await LoadAllAsync();

    private async void CreateLeave_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _employees.Count == 0) return;
        var empOpts = BuildEmployeeOptions();
        var todayStr = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var fields = new PromptField[]
        {
            new("employeeId", "Nhân viên *", InitialValue: empOpts[0].Value, IsRequired: true, Options: empOpts),
            new("leaveType", "Loại nghỉ phép *", InitialValue: "Annual", IsRequired: true, Options:
            [
                new PromptOption("Annual", "Nghỉ phép năm (hưởng lương)"),
                new PromptOption("Sick", "Nghỉ ốm"),
                new PromptOption("Unpaid", "Nghỉ không lương"),
                new PromptOption("Maternity", "Nghỉ thai sản")
            ]),
            new("startDate", "Từ ngày (yyyy-MM-dd) *", InitialValue: todayStr, IsRequired: true, Kind: PromptFieldKind.Date),
            new("endDate", "Đến ngày (yyyy-MM-dd) *", InitialValue: todayStr, IsRequired: true, Kind: PromptFieldKind.Date),
            new("totalDays", "Số ngày nghỉ", InitialValue: "1", IsRequired: true),
            new("reason", "Lý do nghỉ phép *", InitialValue: "", IsRequired: true, IsMultiline: true)
        };

        if (!PromptDialog.TryShow(Window.GetWindow(this)!, "Tạo đơn xin nghỉ phép", fields, out var values)) return;
        if (!Guid.TryParse(values.GetValueOrDefault("employeeId"), out var empId)) return;
        if (!DateOnly.TryParse(values.GetValueOrDefault("startDate"), out var sDate)) return;
        if (!DateOnly.TryParse(values.GetValueOrDefault("endDate"), out var eDate)) return;
        decimal.TryParse(values.GetValueOrDefault("totalDays"), NumberStyles.Any, CultureInfo.InvariantCulture, out var days);

        var created = await _apiClient.CreateLeaveRequestAsync(new
        {
            EmployeeId = empId,
            LeaveType = values.GetValueOrDefault("leaveType") ?? "Annual",
            StartDate = sDate,
            EndDate = eDate,
            TotalDays = days > 0 ? days : 1m,
            Reason = values.GetValueOrDefault("reason") ?? string.Empty
        });
        if (created is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Tạo đơn nghỉ phép thất bại.", true);
            return;
        }
        _statusCallback?.Invoke($"Đã tạo đơn nghỉ phép cho {created.EmployeeName}.", false);
        await LoadAllAsync();
    }

    private async void ApproveLeave_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || LeavesDataGrid.SelectedItem is not ApiClient.LeaveRequestItem item) return;
        if (await _apiClient.ApproveLeaveRequestAsync(item.Id))
        {
            _statusCallback?.Invoke($"Đã duyệt đơn nghỉ phép của {item.EmployeeName} & đồng bộ Chấm công.", false);
            await LoadAllAsync();
        }
    }

    private async void RejectLeave_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || LeavesDataGrid.SelectedItem is not ApiClient.LeaveRequestItem item) return;
        if (await _apiClient.RejectLeaveRequestAsync(item.Id, "Chưa bố trí được người thay ca"))
        {
            _statusCallback?.Invoke($"Đã từ chối đơn nghỉ phép của {item.EmployeeName}.", false);
            await LoadAllAsync();
        }
    }

    private async void CreateOvertime_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _employees.Count == 0) return;
        var empOpts = BuildEmployeeOptions();

        var fields = new PromptField[]
        {
            new("employeeId", "Nhân viên *", InitialValue: empOpts[0].Value, IsRequired: true, Options: empOpts),
            new("workDate", "Ngày tăng ca (yyyy-MM-dd) *", InitialValue: DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), IsRequired: true, Kind: PromptFieldKind.Date),
            new("hours", "Số giờ OT *", InitialValue: "2", IsRequired: true),
            new("multiplier", "Hệ số lương OT *", InitialValue: "1.5", IsRequired: true, Options:
            [
                new PromptOption("1.5", "×1.5 — Ngày thường"),
                new PromptOption("2.0", "×2.0 — Thứ 7 / Chủ nhật"),
                new PromptOption("3.0", "×3.0 — Ngày Lễ / Tết")
            ]),
            new("reason", "Nội dung công việc OT *", InitialValue: "", IsRequired: true, IsMultiline: true)
        };

        if (!PromptDialog.TryShow(Window.GetWindow(this)!, "Đăng ký tăng ca (OT)", fields, out var values)) return;
        if (!Guid.TryParse(values.GetValueOrDefault("employeeId"), out var empId)) return;
        if (!DateOnly.TryParse(values.GetValueOrDefault("workDate"), out var wDate)) return;
        decimal.TryParse(values.GetValueOrDefault("hours"), NumberStyles.Any, CultureInfo.InvariantCulture, out var hours);
        decimal.TryParse(values.GetValueOrDefault("multiplier"), NumberStyles.Any, CultureInfo.InvariantCulture, out var mult);

        var created = await _apiClient.CreateOvertimeRequestAsync(new
        {
            EmployeeId = empId,
            WorkDate = wDate,
            Hours = hours,
            Multiplier = mult > 0 ? mult : 1.5m,
            Reason = values.GetValueOrDefault("reason") ?? string.Empty
        });
        if (created is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Tạo đơn OT thất bại.", true);
            return;
        }
        _statusCallback?.Invoke($"Đã đăng ký OT {created.HoursDisplay} cho {created.EmployeeName}.", false);
        await LoadAllAsync();
    }

    private async void ApproveOvertime_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || OvertimeDataGrid.SelectedItem is not ApiClient.OvertimeRequestItem item) return;
        if (await _apiClient.ApproveOvertimeRequestAsync(item.Id))
        {
            _statusCallback?.Invoke($"Đã duyệt OT ({item.HoursDisplay} {item.MultiplierDisplay}) của {item.EmployeeName}.", false);
            await LoadAllAsync();
        }
    }

    private async void RejectOvertime_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || OvertimeDataGrid.SelectedItem is not ApiClient.OvertimeRequestItem item) return;
        if (await _apiClient.RejectOvertimeRequestAsync(item.Id, "Không nằm trong kế hoạch OT"))
        {
            _statusCallback?.Invoke($"Đã từ chối đơn OT của {item.EmployeeName}.", false);
            await LoadAllAsync();
        }
    }

    private async void CreateContract_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _employees.Count == 0) return;
        var empOpts = BuildEmployeeOptions();

        var fields = new PromptField[]
        {
            new("employeeId", "Nhân viên *", InitialValue: empOpts[0].Value, IsRequired: true, Options: empOpts),
            new("contractNumber", "Số hợp đồng (để trống để tự sinh HDLD-2026-...)", InitialValue: "", IsRequired: false),
            new("contractType", "Loại hợp đồng *", InitialValue: "FixedTerm", IsRequired: true, Options:
            [
                new PromptOption("Probation", "Thử việc (2 tháng)"),
                new PromptOption("FixedTerm", "Có thời hạn (12–36 tháng)"),
                new PromptOption("Indefinite", "Không xác định thời hạn"),
                new PromptOption("Collaborator", "Cộng tác viên / Giảng viên")
            ]),
            new("startDate", "Ngày hiệu lực *", InitialValue: DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), IsRequired: true, Kind: PromptFieldKind.Date),
            new("endDate", "Ngày hết hạn (để trống nếu không thời hạn)", InitialValue: DateTime.Today.AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), IsRequired: false, Kind: PromptFieldKind.Date),
            new("signedSalary", "Lương ký hợp đồng (VND) *", InitialValue: "15000000", IsRequired: true),
            new("notes", "Ghi chú", InitialValue: "", IsRequired: false)
        };

        if (!PromptDialog.TryShow(Window.GetWindow(this)!, "Tạo hợp đồng lao động", fields, out var values)) return;
        if (!Guid.TryParse(values.GetValueOrDefault("employeeId"), out var empId)) return;
        if (!DateOnly.TryParse(values.GetValueOrDefault("startDate"), out var sDate)) return;
        DateOnly? eDate = DateOnly.TryParse(values.GetValueOrDefault("endDate"), out var parsedEnd) ? parsedEnd : null;
        decimal.TryParse(values.GetValueOrDefault("signedSalary"), NumberStyles.Any, CultureInfo.InvariantCulture, out var salary);

        var created = await _apiClient.CreateEmployeeContractAsync(new
        {
            EmployeeId = empId,
            ContractNumber = values.GetValueOrDefault("contractNumber"),
            ContractType = values.GetValueOrDefault("contractType") ?? "FixedTerm",
            StartDate = sDate,
            EndDate = eDate,
            SignedSalary = salary,
            Status = "Active",
            Notes = values.GetValueOrDefault("notes")
        });
        if (created is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Tạo hợp đồng thất bại.", true);
            return;
        }
        _statusCallback?.Invoke($"Đã tạo hợp đồng {created.ContractNumber} cho {created.EmployeeName}.", false);
        await LoadAllAsync();
    }

    private async void DeleteContract_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || ContractsDataGrid.SelectedItem is not ApiClient.EmployeeContractItem item) return;
        if (MessageBox.Show($"Xác nhận xóa hợp đồng {item.ContractNumber}?", "Xóa hợp đồng", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        if (await _apiClient.DeleteEmployeeContractAsync(item.Id))
        {
            _statusCallback?.Invoke($"Đã xóa hợp đồng {item.ContractNumber}.", false);
            await LoadAllAsync();
        }
    }
}
