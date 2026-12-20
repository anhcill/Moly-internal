using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class CscaMolyVipView : UserControl
{
    private static readonly TimeSpan AutoSyncInterval = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan TabActivationMinRefreshInterval = TimeSpan.FromSeconds(3);

    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private bool _isLoading;
    private bool _reloadQueued;
    private bool _isModalOpen;
    private bool _isBusyAction;
    private bool _isConnected;
    private bool _suppressFilterEvents;
    private bool _hasLoadedOnce;
    private DateTime _lastSyncedAtUtc = DateTime.MinValue;
    private readonly DispatcherTimer _autoSyncTimer;

    private readonly ObservableCollection<StudentRowVm> _students = [];
    private readonly ObservableCollection<ClassRowVm> _classes = [];

    public CscaMolyVipView()
    {
        InitializeComponent();
        StudentsDataGrid.ItemsSource = _students;
        ClassesDataGrid.ItemsSource = _classes;

        _autoSyncTimer = new DispatcherTimer { Interval = AutoSyncInterval };
        _autoSyncTimer.Tick += AutoSyncTimer_Tick;
        IsVisibleChanged += CscaMolyVipView_IsVisibleChanged;
        Unloaded += CscaMolyVipView_Unloaded;
    }

    public void Configure(ApiClient apiClient, Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _statusCallback = statusCallback;
    }

    public async Task EnsureLoadedAsync()
    {
        if (_apiClient is null) return;
        if (IsVisible && !_autoSyncTimer.IsEnabled)
            _autoSyncTimer.Start();

        var recentlySynced = _hasLoadedOnce && (DateTime.UtcNow - _lastSyncedAtUtc) < TabActivationMinRefreshInterval;
        if (recentlySynced) return;

        await LoadWorkspaceAsync(silent: _hasLoadedOnce);
        if (InnerTabControl.SelectedItem == InnerTabHistory)
            await LoadHistoryAsync();
    }

    private void CscaMolyVipView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            if (!_autoSyncTimer.IsEnabled)
                _autoSyncTimer.Start();
            if (_apiClient is not null && (DateTime.UtcNow - _lastSyncedAtUtc) >= TabActivationMinRefreshInterval)
                _ = EnsureLoadedAsync();
        }
        else if (_autoSyncTimer.IsEnabled)
        {
            _autoSyncTimer.Stop();
        }
    }

    private void CscaMolyVipView_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_autoSyncTimer.IsEnabled)
            _autoSyncTimer.Stop();
    }

    private async void AutoSyncTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible || _apiClient is null || _isLoading || _isModalOpen || _isBusyAction) return;
        if (Window.GetWindow(this) is not MainWindow { CanPollWorkspace: true }) return;
        await LoadWorkspaceAsync(silent: true);
        if (InnerTabControl.SelectedItem == InnerTabHistory)
            await LoadHistoryAsync();
    }

    public Task LoadWorkspaceAsync() => LoadWorkspaceAsync(silent: false);

    private async Task LoadWorkspaceAsync(bool silent)
    {
        if (_apiClient is null) return;
        if (_isLoading)
        {
            if (!silent) _reloadQueued = true;
            return;
        }
        _isLoading = true;
        try
        {
            var selectedEmails = _students
                .Where(s => s.IsSelected)
                .Select(s => s.Email)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var selectedClassId = (ClassFilterCombo.SelectedItem as ComboBoxItem)?.Tag as Guid?;
            var subjectCode = GetComboTag(SubjectFilterCombo, "ALL");
            var syncStatus = GetComboTag(StatusFilterCombo, "ALL");
            var paymentFilter = GetComboTag(PaymentFilterCombo, "PaidOrPartial");
            var classType = GetComboTag(ClassTypeFilterCombo, "LIVE");
            var lifecycle = GetComboTag(LifecycleFilterCombo, "ALL");
            var includeTrial = ExcludeTrialCheckBox.IsChecked != true;

            var data = await _apiClient.GetMolyVipLiveStudentsAsync(
                search: StudentSearchBox.Text,
                classId: selectedClassId,
                subjectCode: subjectCode,
                syncStatus: syncStatus,
                classType: classType,
                paymentFilter: paymentFilter,
                classLifecycle: lifecycle,
                includeTrial: includeTrial,
                includeEndedClasses: true);

            if (data is null) return;
            _hasLoadedOnce = true;
            _isConnected = data.Connected;
            _lastSyncedAtUtc = DateTime.UtcNow;

            var syncedTime = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            ConnectionStatusText.Text = data.Connected
                ? $"● Đã kết nối Moly Studio · Tự đồng bộ {syncedTime}"
                : "⚠ Chưa kết nối Moly Studio";
            ConnectionBadge.Background = data.Connected
                ? new SolidColorBrush(Color.FromArgb(40, 16, 185, 129))
                : new SolidColorBrush(Color.FromArgb(40, 245, 158, 11));
            ConnectionStatusText.Foreground = data.Connected
                ? new SolidColorBrush(Color.FromRgb(16, 185, 129))
                : new SolidColorBrush(Color.FromRgb(245, 158, 11));

            if (!string.IsNullOrWhiteSpace(data.ConnectionMessage) && !data.Connected)
            {
                WorkspaceHintText.Text = data.ConnectionMessage;
            }
            else
            {
                WorkspaceHintText.Text =
                    $"Danh sách học viên & trạng thái VIP tự động đồng bộ mỗi 45 giây — duyệt cấp vẫn bấm tay. Có {data.Summary.UnmappedClassCount} lớp chưa gán môn.";
            }

            KpiTotalStudents.Text = data.Summary.TotalStudents.ToString(CultureInfo.InvariantCulture);
            KpiNeedsApproval.Text = data.Summary.NeedsApprovalCount.ToString(CultureInfo.InvariantCulture);
            KpiMissingSubjects.Text = data.Summary.MissingSubjectsCount.ToString(CultureInfo.InvariantCulture);
            KpiPendingWaiting.Text = data.Summary.PendingWaitingCount.ToString(CultureInfo.InvariantCulture);
            KpiCovered.Text = data.Summary.CoveredCount.ToString(CultureInfo.InvariantCulture);
            KpiClassLifecycle.Text = $"{data.Summary.EndingSoonClassCount} / {data.Summary.EndedClassCount}";
            MissingEmailNoticeText.Text = data.Summary.StudentsMissingEmailCount > 0
                ? $"⚠ {data.Summary.StudentsMissingEmailCount} lượt ghi danh chưa có email (không thể cấp VIP)."
                : string.Empty;

            if (!ClassFilterCombo.IsDropDownOpen)
                PopulateClassFilter(data.Classes, selectedClassId);

            _students.Clear();
            foreach (var s in data.Students)
            {
                var vm = new StudentRowVm(s);
                if (selectedEmails.Contains(vm.Email))
                    vm.IsSelected = true;
                _students.Add(vm);
            }

            _suppressFilterEvents = true;
            _classes.Clear();
            foreach (var c in data.Classes)
            {
                _classes.Add(new ClassRowVm(c));
            }
            _suppressFilterEvents = false;

            if (!silent)
                _statusCallback?.Invoke($"Đã đồng bộ {data.Students.Count} học viên & trạng thái VIP Moly ({syncedTime}).", false);
        }
        catch (Exception ex)
        {
            _statusCallback?.Invoke($"Lỗi tải dữ liệu VIP Moly: {ex.Message}", true);
        }
        finally
        {
            _isLoading = false;
            if (_reloadQueued)
            {
                _reloadQueued = false;
                _ = LoadWorkspaceAsync(silent: false);
            }
        }
    }

    private void PopulateClassFilter(IReadOnlyList<ApiClient.MolyVipClassOverviewItem> classes, Guid? currentSelection)
    {
        _suppressFilterEvents = true;
        try
        {
            ClassFilterCombo.Items.Clear();
            ClassFilterCombo.Items.Add(new ComboBoxItem { Content = "Tất cả lớp học", Tag = null, IsSelected = !currentSelection.HasValue });
            foreach (var c in classes)
            {
                var suffix = c.LifecycleStatus == "Ended" ? " [Đã KT]"
                    : c.LifecycleStatus == "EndingSoon" ? $" [Sắp KT {c.DaysRemaining}n]"
                    : string.Empty;
                var item = new ComboBoxItem
                {
                    Content = $"{c.Code} — {c.Name}{suffix}",
                    Tag = c.ClassId,
                    IsSelected = currentSelection.HasValue && currentSelection.Value == c.ClassId
                };
                ClassFilterCombo.Items.Add(item);
            }
            if (ClassFilterCombo.SelectedIndex < 0)
                ClassFilterCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    private async Task LoadHistoryAsync()
    {
        if (_apiClient is null) return;
        try
        {
            var items = await _apiClient.GetMolyVipGrantHistoryAsync(HistorySearchBox.Text, 150) ?? [];
            HistoryDataGrid.ItemsSource = items;
        }
        catch (Exception ex)
        {
            _statusCallback?.Invoke($"Lỗi tải lịch sử cấp VIP: {ex.Message}", true);
        }
    }

    private async void SyncCatalogAndRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        try
        {
            var catalog = await _apiClient.SyncMolyVipCatalogAsync();
            await LoadWorkspaceAsync();
            if (catalog is not null)
            {
                _statusCallback?.Invoke(
                    catalog.Connected
                        ? $"Đồng bộ Moly thành công ({catalog.Subjects.Count} môn, {catalog.Packages.Count} gói VIP)."
                        : catalog.ConnectionMessage ?? "Chưa kết nối được Moly Studio.",
                    !catalog.Connected);
            }
        }
        catch (Exception ex)
        {
            _statusCallback?.Invoke($"Đồng bộ Moly thất bại: {ex.Message}", true);
        }
    }

    private async void AutoMapSubjects_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        try
        {
            var res = await _apiClient.AutoMapClassMolySubjectsAsync();
            await LoadWorkspaceAsync();
            if (res is not null)
            {
                var msg = $"Đã tự động gán môn cho {res.UpdatedCount} lớp." +
                    (res.UnresolvedCount > 0 ? $" Còn {res.UnresolvedCount} lớp chưa nhận diện được: {string.Join(", ", res.UnresolvedClasses)}" : string.Empty);
                MessageBox.Show(Window.GetWindow(this), msg, "Tự động gán môn học Moly", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Lỗi gán môn", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ClassSubjectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents || _apiClient is null) return;
        if (sender is not ComboBox combo || combo.Tag is not ClassRowVm row) return;
        var newCode = (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var normalizedNew = string.IsNullOrWhiteSpace(newCode) ? null : newCode;
        if (string.Equals(row.Source.MolySubjectCode, normalizedNew, StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            await _apiClient.UpdateClassMolySubjectAsync(row.ClassId, normalizedNew);
            await LoadWorkspaceAsync();
            _statusCallback?.Invoke($"Đã cập nhật môn Moly cho lớp {row.Code}.", false);
        }
        catch (Exception ex)
        {
            _suppressFilterEvents = true;
            combo.SelectedValue = row.Source.MolySubjectCode ?? string.Empty;
            _suppressFilterEvents = false;
            _statusCallback?.Invoke($"Lỗi cập nhật môn lớp {row.Code}: {ex.Message}", true);
        }
    }

    private void FilterControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressFilterEvents || !_hasLoadedOnce) return;
        _ = LoadWorkspaceAsync();
    }

    private void ApplyFilters_Click(object sender, RoutedEventArgs e) => _ = LoadWorkspaceAsync();

    private void StudentSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = LoadWorkspaceAsync();
    }

    private void HistorySearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = LoadHistoryAsync();
    }

    private void SelectAllNeedsGrant_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _students)
        {
            row.IsSelected = row.Source.SyncStatus is "NeedsGrant" or "MissingSubjects" or "NeedsPending" or "Expired";
        }
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _students) row.IsSelected = false;
    }

    private void ApproveSingleRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StudentRowVm row)
        {
            _ = ApproveStudentsAsync([row]);
        }
    }

    private void ApproveSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _students.Where(s => s.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Hãy tích chọn ít nhất 1 học viên để duyệt cấp VIP.", "Chưa chọn học viên", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _ = ApproveStudentsAsync(selected);
    }

    private async Task ApproveStudentsAsync(List<StudentRowVm> targets)
    {
        if (_apiClient is null || _isBusyAction) return;
        var owner = Window.GetWindow(this);
        if (!_isConnected)
        {
            MessageBox.Show(owner, "Chưa kết nối được CSCA-MOLI.STUDIO. Hãy bấm 'Đồng bộ Moly & Làm mới' trước khi duyệt cấp VIP.", "Mất kết nối Moly Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _isBusyAction = true;
        try
        {
            var hasEnded = targets.Any(t => t.Source.HasEndedClassOnly);
            var hasEndingSoon = targets.Any(t => t.Source.HasEndingSoonClass);
            string? warning = null;
            if (hasEnded)
                warning = "⚠ Lưu ý: Có học viên chỉ thuộc lớp ĐÃ KẾT THÚC. Hãy kiểm tra lại trước khi xác nhận duyệt cấp.";
            else if (hasEndingSoon)
                warning = "ℹ Gợi ý: Có học viên thuộc lớp SẮP KẾT THÚC (≤ 14 ngày). Bạn có thể tích 'Dùng ngày kết thúc lớp' hoặc chọn số ngày phù hợp.";

            var preview = targets.Select(t =>
            {
                var subjects = t.Source.MissingSubjects.Count > 0 ? t.Source.MissingSubjects : t.Source.RequiredSubjects;
                var hint = t.Source.MolyExists ? "Cấp ngay (+ mail kích hoạt)" : "Tạo Pending (+ mail mời vào Moly)";
                return (t.StudentName, t.Email, ApiClient.FormatMolySubjectList(subjects), hint);
            }).ToList();

            _isModalOpen = true;
            MolyVipGrantDialogResult options;
            try
            {
                if (!MolyVipGrantDialog.TryShow(
                    owner,
                    "Duyệt tay cấp VIP CSCA-MOLI.STUDIO",
                    $"Xác nhận cấp VIP cho {targets.Count} học viên theo đúng môn học đã đăng ký:",
                    preview,
                    warning,
                    "Học viên lớp Live",
                    out options))
                {
                    return;
                }
            }
            finally
            {
                _isModalOpen = false;
            }

            var payload = new ApiClient.GrantMolyVipPayload(
                Targets: targets.Select(t => new ApiClient.GrantMolyVipTargetPayload(
                    t.Email,
                    t.StudentName,
                    SourceClassCodes: string.Join(", ", t.Source.Enrollments.Select(en => en.ClassCode).Distinct()),
                    FixedExpiresAt: options.UseClassEndDate ? t.Source.SuggestedEndDate : null)).ToList(),
                SubjectMode: options.SubjectMode,
                Tier: options.Tier,
                DurationDays: options.DurationDays,
                UseClassEndDate: options.UseClassEndDate,
                AllowPending: options.AllowPending,
                SendEmail: options.SendEmail,
                Reason: options.Reason,
                PaymentFilter: GetComboTag(PaymentFilterCombo, "PaidOrPartial"),
                ClassTypeFilter: GetComboTag(ClassTypeFilterCombo, "LIVE"),
                IncludeTrial: ExcludeTrialCheckBox.IsChecked != true,
                IncludeEndedClasses: true);

            var res = await _apiClient.GrantMolyVipAsync(payload);
            await LoadWorkspaceAsync();
            if (res is not null)
            {
                ShowGrantSummaryDialog(owner, "Kết quả duyệt cấp VIP Moly", res, options.SendEmail);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Lỗi duyệt cấp VIP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isBusyAction = false;
        }
    }

    private async void ApproveEntireClass_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _isBusyAction || sender is not Button btn || btn.Tag is not ClassRowVm cls) return;
        var owner = Window.GetWindow(this);

        if (!_isConnected)
        {
            MessageBox.Show(owner, "Chưa kết nối được CSCA-MOLI.STUDIO. Hãy bấm 'Đồng bộ Moly & Làm mới' trước.", "Mất kết nối Moly Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(cls.SelectedSubjectCode))
        {
            MessageBox.Show(owner, $"Lớp {cls.Code} chưa được gán môn Moly Studio. Hãy chọn môn trước khi duyệt cả lớp.", "Chưa gán môn học", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _isBusyAction = true;
        try
        {
            string? warning = cls.LifecycleStatus switch
            {
                "Ended" => $"⚠ CẢNH BÁO: Lớp {cls.Code} ({cls.Name}) ĐÃ KẾT THÚC ({cls.EndDateDisplay}). Chỉ tiếp tục nếu bạn thực sự muốn cấp VIP cho lớp đã kết thúc.",
                "EndingSoon" => $"ℹ GỢI Ý: Lớp {cls.Code} sắp kết thúc vào {cls.EndDateDisplay} (còn {cls.Source.DaysRemaining} ngày).",
                _ => null
            };

            var classStudents = await _apiClient.GetMolyVipLiveStudentsAsync(
                classId: cls.ClassId,
                classType: "ALL",
                paymentFilter: GetComboTag(PaymentFilterCombo, "PaidOrPartial"),
                includeTrial: true,
                includeEndedClasses: true);

            var eligible = (classStudents?.Students ?? [])
                .Where(s => s.MissingSubjects.Count > 0)
                .ToList();

            if (eligible.Count == 0)
            {
                MessageBox.Show(owner, $"Tất cả học viên đủ điều kiện trong lớp {cls.Code} đã có đủ VIP (hoặc chưa có email).", "Không có học viên cần cấp", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var preview = eligible.Select(s => (
                s.StudentName,
                s.Email,
                ApiClient.FormatMolySubjectList(s.MissingSubjects),
                s.MolyExists ? "Cấp ngay (+ mail kích hoạt)" : "Tạo Pending (+ mail mời vào Moly)")).ToList();

            _isModalOpen = true;
            MolyVipGrantDialogResult options;
            try
            {
                if (!MolyVipGrantDialog.TryShow(
                    owner,
                    $"Duyệt cấp VIP cho cả lớp {cls.Code}",
                    $"Lớp {cls.Name} ({cls.Source.SubjectDisplay}) — {eligible.Count} học viên đang chờ duyệt:",
                    preview,
                    warning,
                    $"Học viên lớp {cls.Code} ({cls.Name})",
                    out options))
                {
                    return;
                }
            }
            finally
            {
                _isModalOpen = false;
            }

            var payload = new ApiClient.GrantMolyVipPayload(
                Targets: [],
                ApproveClassId: cls.ClassId,
                SubjectMode: options.SubjectMode,
                Tier: options.Tier,
                DurationDays: options.DurationDays,
                UseClassEndDate: options.UseClassEndDate,
                AllowPending: options.AllowPending,
                SendEmail: options.SendEmail,
                Reason: options.Reason,
                PaymentFilter: GetComboTag(PaymentFilterCombo, "PaidOrPartial"),
                ClassTypeFilter: "ALL",
                IncludeTrial: true,
                IncludeEndedClasses: true);

            var res = await _apiClient.GrantMolyVipAsync(payload);
            await LoadWorkspaceAsync();
            if (res is not null)
            {
                ShowGrantSummaryDialog(owner, $"Kết quả duyệt lớp {cls.Code}", res, options.SendEmail);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Lỗi duyệt lớp", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isBusyAction = false;
        }
    }

    private static void ShowGrantSummaryDialog(
        Window? owner, string title, ApiClient.GrantMolyVipResponseItem res, bool sendEmail)
    {
        var emailSentCount = res.EmailSentCount > 0
            ? res.EmailSentCount
            : res.Results.Count(r => r.Success && r.EmailSent);
        var emailWarnings = res.Results
            .Where(r => r.Success && !string.IsNullOrWhiteSpace(r.EmailWarning))
            .ToList();
        var idempotentCount = res.Results.Count(r => r.Success && r.Idempotent && !r.EmailSent);

        var lines = new List<string>
        {
            "Hoàn tất duyệt cấp VIP:",
            $"• Cấp ngay (đã có TK Moly): {res.GrantedCount}",
            $"• Tạo Pending (chờ HV đăng ký/vào Moly): {res.PendingCount}",
            $"• Bỏ qua (đã đủ môn): {res.SkippedCount}",
            $"• Lỗi cấp VIP: {res.FailedCount}"
        };

        if (sendEmail)
        {
            lines.Add($"• Email đã gửi thành công: {emailSentCount}");
            if (emailWarnings.Count > 0)
                lines.Add($"• Email gửi lỗi / bị chặn: {emailWarnings.Count}");
            if (idempotentCount > 0)
                lines.Add($"• Đã cấp/Pending trước đó (không gửi trùng mail): {idempotentCount}");
        }
        else
        {
            lines.Add("• Email thông báo: Đã tắt (không gửi)");
        }

        var msg = string.Join("\n", lines);

        if (emailWarnings.Count > 0)
        {
            var shownWarnings = emailWarnings.Take(8).ToList();
            msg += "\n\n⚠ Cảnh báo gửi email (VIP vẫn đã được cấp / tạo Pending):\n" +
                string.Join("\n", shownWarnings.Select(w => $"• {w.Email} ({w.StudentName}): {w.EmailWarning}"));
            if (emailWarnings.Count > shownWarnings.Count)
                msg += $"\n... và {emailWarnings.Count - shownWarnings.Count} cảnh báo khác (xem tab Lịch sử).";
        }

        var failures = res.Results.Where(r => !r.Success).Take(6).ToList();
        if (failures.Count > 0)
        {
            msg += "\n\nChi tiết lỗi cấp VIP:\n" + string.Join("\n", failures.Select(f => $"• {f.Email}: {f.Message}"));
            if (res.FailedCount > failures.Count)
                msg += $"\n... và {res.FailedCount - failures.Count} học viên khác (xem tab Lịch sử).";
        }

        var icon = res.FailedCount > 0 || emailWarnings.Count > 0
            ? MessageBoxImage.Warning
            : MessageBoxImage.Information;
        MessageBox.Show(owner, msg, title, MessageBoxButton.OK, icon);
    }

    private void FilterByClassRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ClassRowVm cls) return;
        _suppressFilterEvents = true;
        foreach (ComboBoxItem item in ClassFilterCombo.Items)
        {
            if (item.Tag is Guid id && id == cls.ClassId)
            {
                ClassFilterCombo.SelectedItem = item;
                break;
            }
        }
        _suppressFilterEvents = false;
        InnerTabControl.SelectedItem = InnerTabStudents;
        _ = LoadWorkspaceAsync();
    }

    private async void RevokeSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _isBusyAction) return;
        var owner = Window.GetWindow(this);
        var checkedRows = _students.Where(s => s.IsSelected).ToList();
        var targets = checkedRows.Count > 0
            ? checkedRows
            : (StudentsDataGrid.SelectedItem is StudentRowVm selectedRow ? [selectedRow] : new List<StudentRowVm>());

        if (targets.Count == 0)
        {
            MessageBox.Show(owner, "Hãy chọn hoặc tích ít nhất 1 học viên cần thu hồi VIP.", "Chưa chọn học viên", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _isBusyAction = true;
        try
        {
            _isModalOpen = true;
            MessageBoxResult confirm;
            try
            {
                var summaryList = string.Join("\n", targets.Take(5).Select(t => $"• {t.StudentName} ({t.Email})"));
                if (targets.Count > 5) summaryList += $"\n... và {targets.Count - 5} học viên khác";
                confirm = MessageBox.Show(
                    owner,
                    $"Chắc chắn thu hồi VIP lớp Live & hủy Pending VIP trên Moly Studio của {targets.Count} học viên sau?\n(Các gói VIP học viên tự mua riêng trên web vẫn được giữ nguyên.)\n\n{summaryList}",
                    "Xác nhận thu hồi VIP lớp Live",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
            }
            finally
            {
                _isModalOpen = false;
            }
            if (confirm != MessageBoxResult.Yes) return;

            var okCount = 0;
            var errs = new List<string>();
            foreach (var row in targets)
            {
                try
                {
                    var res = await _apiClient.RevokeMolyVipAsync(row.Email, cancelPending: true, revokeAllSources: false);
                    if (res?.Success == true) okCount++;
                    else errs.Add($"{row.Email}: {res?.Message ?? "Thất bại"}");
                }
                catch (Exception ex)
                {
                    errs.Add($"{row.Email}: {ex.Message}");
                }
            }

            await LoadWorkspaceAsync();
            if (errs.Count == 0)
            {
                _statusCallback?.Invoke($"Đã thu hồi VIP lớp Live cho {okCount} học viên.", false);
            }
            else
            {
                MessageBox.Show(
                    owner,
                    $"Thu hồi thành công: {okCount}/{targets.Count}\nLỗi:\n" + string.Join("\n", errs.Take(6)),
                    "Kết quả thu hồi VIP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        finally
        {
            _isBusyAction = false;
        }
    }

    private void InnerTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, InnerTabControl)) return;
        if (InnerTabControl.SelectedItem == InnerTabHistory)
            _ = LoadHistoryAsync();
    }

    private void LoadHistory_Click(object sender, RoutedEventArgs e) => _ = LoadHistoryAsync();

    private void KpiAll_Click(object sender, MouseButtonEventArgs e) => SelectStatusFilter("ALL");
    private void KpiNeedsApproval_Click(object sender, MouseButtonEventArgs e) => SelectStatusFilter("NeedsAction");
    private void KpiMissingSubjects_Click(object sender, MouseButtonEventArgs e) => SelectStatusFilter("MissingSubjects");
    private void KpiPending_Click(object sender, MouseButtonEventArgs e) => SelectStatusFilter("PendingCreated");
    private void KpiCovered_Click(object sender, MouseButtonEventArgs e) => SelectStatusFilter("Covered");
    private void KpiClassesHint_Click(object sender, MouseButtonEventArgs e) => InnerTabControl.SelectedItem = InnerTabClasses;

    private void SelectStatusFilter(string tag)
    {
        InnerTabControl.SelectedItem = InnerTabStudents;
        _suppressFilterEvents = true;
        foreach (ComboBoxItem item in StatusFilterCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                StatusFilterCombo.SelectedItem = item;
                break;
            }
        }
        _suppressFilterEvents = false;
        _ = LoadWorkspaceAsync();
    }

    private static string GetComboTag(ComboBox combo, string fallback)
        => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? fallback;

    private sealed class StudentRowVm : INotifyPropertyChanged
    {
        private bool _isSelected;

        public StudentRowVm(ApiClient.MolyVipLiveStudentItem source) => Source = source;

        public ApiClient.MolyVipLiveStudentItem Source { get; }
        public string StudentName => Source.StudentName;
        public string Email => Source.Email;
        public string ClassesSummary => string.Join(", ", Source.Enrollments.Select(e => $"{e.ClassCode} ({e.ClassName})"));
        public string RequiredSubjectsDisplay => ApiClient.FormatMolySubjectList(Source.RequiredSubjects);
        public string CurrentVipDisplay
        {
            get
            {
                var parts = new List<string>();
                if (Source.MolyIsActiveVip)
                {
                    var label = string.Equals(Source.MolyTier, "premium", StringComparison.OrdinalIgnoreCase) ? "Pre" : "VIP";
                    var subjects = Source.MolyCurrentSubjects.Count > 0
                        ? ApiClient.FormatMolySubjectList(Source.MolyCurrentSubjects)
                        : (label == "Pre" ? "Tất cả môn" : "—");
                    parts.Add($"{label}: {subjects}");
                }
                if (Source.MolyPendingSubjects.Count > 0)
                {
                    parts.Add($"Pending: {ApiClient.FormatMolySubjectList(Source.MolyPendingSubjects)}");
                }
                return parts.Count > 0 ? string.Join(" + ", parts) : "Chưa có";
            }
        }
        public string MissingSubjectsDisplay => Source.MissingSubjects.Count > 0
            ? ApiClient.FormatMolySubjectList(Source.MissingSubjects)
            : "Đủ môn";
        public string ExpiresDisplay => Source.MolyExpiresAt.HasValue
            ? DateTime.SpecifyKind(Source.MolyExpiresAt.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "—";
        public string StatusWithLifecycleHint => Source.HasEndedClassOnly
            ? $"{Source.SyncStatusLabel} · [Lớp đã KT]"
            : Source.HasEndingSoonClass
                ? $"{Source.SyncStatusLabel} · [Sắp KT]"
                : Source.SyncStatusLabel;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class ClassRowVm
    {
        public ClassRowVm(ApiClient.MolyVipClassOverviewItem source)
        {
            Source = source;
            SelectedSubjectCode = source.MolySubjectCode ?? string.Empty;
        }

        public ApiClient.MolyVipClassOverviewItem Source { get; }
        public Guid ClassId => Source.ClassId;
        public string Code => Source.Code;
        public string Name => Source.Name;
        public string Batch => Source.Batch;
        public string ClassType => Source.ClassType;
        public string LifecycleStatus => Source.LifecycleStatus;
        public string LifecycleDisplay => Source.LifecycleDisplay;
        public string EndDateDisplay => Source.EndDateDisplay;
        public int EligiblePendingApprovalCount => Source.EligiblePendingApprovalCount;
        public string StudentsCountDisplay => $"{Source.TotalStudents} ({Source.StudentsWithEmail})";
        public string SelectedSubjectCode { get; set; }
    }
}
