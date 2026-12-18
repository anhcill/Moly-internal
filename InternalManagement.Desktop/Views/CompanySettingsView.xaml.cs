using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class CompanySettingsView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private Action<IReadOnlyList<string>, string?>? _onSettingsSaved;

    private ApiClient.CompanySettingsItem? _settings;
    private ApiClient.BillingOverviewItem? _billing;
    private ApiClient.AdminControlPlaneSummaryItem? _controlPlane;
    private List<ApiClient.BranchItem> _branches = [];
    private readonly Dictionary<string, bool> _workingModules = new(StringComparer.OrdinalIgnoreCase);

    private bool _isLoaded;
    private bool _canManage;
    private bool _isSuperAdmin;
    private bool _isUpdatingUi;

    public CompanySettingsView()
    {
        InitializeComponent();
    }

    public void Configure(
        ApiClient apiClient,
        ApiClient.UserInfo? currentUser,
        Action<string, bool>? statusCallback = null,
        Action<IReadOnlyList<string>, string?>? onSettingsSaved = null)
    {
        _apiClient = apiClient;
        _statusCallback = statusCallback;
        _onSettingsSaved = onSettingsSaved;

        var perms = currentUser?.Permissions ?? [];
        _canManage = perms.Any(p => string.Equals(p, "Permissions.Users.Manage", StringComparison.OrdinalIgnoreCase));
        _isSuperAdmin = currentUser?.Roles?.Any(r => string.Equals(r, "SuperAdmin", StringComparison.OrdinalIgnoreCase)) == true;

        SaveProfileButton.Visibility = _canManage ? Visibility.Visible : Visibility.Collapsed;
        SaveModulesButton.Visibility = _canManage ? Visibility.Visible : Visibility.Collapsed;
        CreateBranchButton.Visibility = _canManage ? Visibility.Visible : Visibility.Collapsed;
        EditBranchButton.Visibility = _canManage ? Visibility.Visible : Visibility.Collapsed;
        DeleteBranchButton.Visibility = _canManage ? Visibility.Visible : Visibility.Collapsed;
    }

    public async Task EnsureLoadedAsync(bool force = false)
    {
        if (_apiClient is null) return;
        if (_isLoaded && !force) return;
        await LoadAllAsync();
    }

    private async Task LoadAllAsync()
    {
        if (_apiClient is null) return;

        BackendNoticeBanner.Visibility = Visibility.Collapsed;
        SetStatus("Đang tải cấu hình doanh nghiệp & danh sách chi nhánh...");

        var settingsTask = _apiClient.GetCompanySettingsAsync();
        var branchesTask = _apiClient.GetBranchesAsync();
        var billingTask = _apiClient.GetBillingOverviewAsync();
        var controlPlaneTask = _isSuperAdmin ? _apiClient.GetAdminTenantsOverviewAsync() : Task.FromResult<ApiClient.AdminControlPlaneSummaryItem?>(null);
        await Task.WhenAll(settingsTask, branchesTask, billingTask, controlPlaneTask);

        var settings = settingsTask.Result;
        var branches = branchesTask.Result;
        var billing = billingTask.Result;
        var controlPlane = controlPlaneTask.Result;

        if (settings is null && branches is null && billing is null)
        {
            var err = _apiClient.LastManagementOperationError ?? _apiClient.TakeLastApiError();
            var isNotDeployed = !string.IsNullOrWhiteSpace(err) && err.Contains("404", StringComparison.OrdinalIgnoreCase);
            BackendNoticeText.Text = isNotDeployed
                ? "API cài đặt công ty & gói dịch vụ SaaS (/api/v1/company/settings, /api/v1/billing/overview) chưa được deploy lên máy chủ hiện tại. Hãy deploy Backend + migration lên Railway để sử dụng trực tiếp."
                : (string.IsNullOrWhiteSpace(err) ? "Không thể tải cấu hình công ty từ máy chủ." : err);
            BackendNoticeBanner.Visibility = Visibility.Visible;
            SetStatus("Chưa tải được cấu hình doanh nghiệp", isError: true);
            return;
        }

        _settings = settings;
        _branches = branches ?? [];
        _billing = billing;
        _controlPlane = controlPlane;
        _isLoaded = true;

        BindSettingsForm();
        RenderModulesGrid();
        BranchesDataGrid.ItemsSource = _branches;
        BindBillingTab();
        BindControlPlaneTab();
        UpdateKpis();

        if (_billing is null)
        {
            var err = _apiClient.LastManagementOperationError ?? _apiClient.TakeLastApiError();
            BackendNoticeText.Text = string.IsNullOrWhiteSpace(err)
                ? "Không tải được thông tin gói dịch vụ & hạn mức SaaS. Bấm Thử lại để tải lại."
                : $"Không tải được thông tin gói dịch vụ SaaS: {err}";
            BackendNoticeBanner.Visibility = Visibility.Visible;
        }

        SetStatus($"Đã tải cấu hình doanh nghiệp · {_branches.Count.ToString(CultureInfo.InvariantCulture)} chi nhánh");
    }

    private void BindSettingsForm()
    {
        if (_settings is null) return;
        _isUpdatingUi = true;
        try
        {
            CompanyNameBox.Text = _settings.Name;
            BrandNameBox.Text = _settings.BrandName;
            TaxNumberBox.Text = _settings.TaxNumber ?? string.Empty;
            PhoneBox.Text = _settings.PhoneNumber ?? string.Empty;
            EmailBox.Text = _settings.Email ?? string.Empty;
            AddressBox.Text = _settings.Address ?? string.Empty;
            WebsiteBox.Text = _settings.Website ?? string.Empty;
            LogoUrlBox.Text = _settings.LogoUrl ?? string.Empty;
            PrimaryColorBox.Text = string.IsNullOrWhiteSpace(_settings.PrimaryColor) ? "#4F46E5" : _settings.PrimaryColor;
            InvoiceFooterBox.Text = _settings.InvoiceFooterNote ?? string.Empty;

            SelectComboByText(TimezoneCombo, _settings.Timezone);
            SelectComboByText(CurrencyCombo, _settings.CurrencyCode);

            _workingModules.Clear();
            foreach (var m in _settings.Modules)
                _workingModules[m.ModuleCode] = m.IsEnabled;
        }
        finally
        {
            _isUpdatingUi = false;
        }

        UpdateLivePreview();
    }

    private void UpdateKpis()
    {
        if (_settings is not null)
        {
            KpiTenantCodeText.Text = _settings.Code;
            KpiBrandNameText.Text = _settings.BrandName;
            var enabledCount = _workingModules.Values.Count(v => v);
            var totalModules = Math.Max(1, _settings.Modules.Count);
            KpiEnabledModulesText.Text = $"{enabledCount.ToString(CultureInfo.InvariantCulture)} / {totalModules.ToString(CultureInfo.InvariantCulture)}";
            KpiCurrencyText.Text = _settings.CurrencyCode;
            KpiTimezoneText.Text = _settings.Timezone;
        }

        KpiBranchCountText.Text = _branches.Count.ToString(CultureInfo.InvariantCulture);
        var activeBranches = _branches.Count(b => b.IsActive);
        KpiActiveBranchesText.Text = $"{activeBranches.ToString(CultureInfo.InvariantCulture)} đang hoạt động";
    }

    private void UpdateLivePreview()
    {
        var brand = string.IsNullOrWhiteSpace(BrandNameBox.Text) ? "MOLY Group" : BrandNameBox.Text.Trim();
        var legal = string.IsNullOrWhiteSpace(CompanyNameBox.Text) ? brand : CompanyNameBox.Text.Trim();
        var tax = string.IsNullOrWhiteSpace(TaxNumberBox.Text) ? "Chưa cập nhật" : TaxNumberBox.Text.Trim();
        var addr = string.IsNullOrWhiteSpace(AddressBox.Text) ? "Chưa cập nhật địa chỉ" : AddressBox.Text.Trim();
        var phone = PhoneBox.Text?.Trim();
        var email = EmailBox.Text?.Trim();
        var contactParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(phone)) contactParts.Add($"Hotline: {phone}");
        if (!string.IsNullOrWhiteSpace(email)) contactParts.Add($"Email: {email}");

        PreviewBrandTitle.Text = brand;
        PreviewLegalName.Text = legal.ToUpper(CultureInfo.CurrentCulture);
        PreviewTaxText.Text = $"MST: {tax}";
        PreviewAddressText.Text = $"Địa chỉ: {addr}";
        PreviewContactText.Text = contactParts.Count > 0 ? string.Join(" · ", contactParts) : "Hotline / Email liên hệ";
        PreviewFooterNote.Text = string.IsNullOrWhiteSpace(InvoiceFooterBox.Text)
            ? "Ghi chú chân trang sẽ hiển thị tại đây."
            : InvoiceFooterBox.Text.Trim();

        var initials = string.Concat(brand.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0])).ToUpperInvariant();
        PreviewLogoInitials.Text = string.IsNullOrWhiteSpace(initials) ? "ML" : (initials.Length > 2 ? initials[..2] : initials);

        try
        {
            var color = (Color)ColorConverter.ConvertFromString(PrimaryColorBox.Text.Trim());
            var brush = new SolidColorBrush(color);
            PreviewAccentBar.Background = brush;
            PreviewLogoBadge.Background = brush;
        }
        catch
        {
            // Keep current color while user is typing hex code
        }
    }

    private void RenderModulesGrid()
    {
        ModulesCardsHost.Children.Clear();
        if (_settings is null) return;

        foreach (var module in _settings.Modules)
        {
            var isEnabled = _workingModules.TryGetValue(module.ModuleCode, out var v) ? v : module.IsEnabled;

            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 10, 10)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, isEnabled ? "PrimaryBrush" : "BorderLightBrush");

            var root = new DockPanel();

            var toggleCheck = new CheckBox
            {
                Content = isEnabled ? "Đang bật" : "Đang tắt",
                IsChecked = isEnabled,
                IsEnabled = _canManage,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            toggleCheck.SetResourceReference(CheckBox.ForegroundProperty, isEnabled ? "SurfaceSuccessTextBrush" : "TextMutedBrush");
            DockPanel.SetDock(toggleCheck, Dock.Right);
            root.Children.Add(toggleCheck);

            var iconBorder = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            iconBorder.SetResourceReference(Border.BackgroundProperty, isEnabled ? "SurfaceAccentBgBrush" : "CardAltBgBrush");
            var iconText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Text = GetModuleGlyph(module.ModuleCode),
                FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            iconText.SetResourceReference(TextBlock.ForegroundProperty, isEnabled ? "PrimaryBrush" : "TextMutedBrush");
            iconBorder.Child = iconText;
            DockPanel.SetDock(iconBorder, Dock.Left);
            root.Children.Add(iconBorder);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            var titleText = new TextBlock
            {
                Text = module.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
            titleRow.Children.Add(titleText);

            var codeBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            codeBadge.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            var codeText = new TextBlock
            {
                Text = module.ModuleCode,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold
            };
            codeText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            codeBadge.Child = codeText;
            titleRow.Children.Add(codeBadge);

            var descText = new TextBlock
            {
                Text = module.Description,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            descText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            info.Children.Add(titleRow);
            info.Children.Add(descText);
            root.Children.Add(info);

            toggleCheck.Click += (_, _) =>
            {
                var next = toggleCheck.IsChecked == true;
                _workingModules[module.ModuleCode] = next;
                toggleCheck.Content = next ? "Đang bật" : "Đang tắt";
                toggleCheck.SetResourceReference(CheckBox.ForegroundProperty, next ? "SurfaceSuccessTextBrush" : "TextMutedBrush");
                card.SetResourceReference(Border.BorderBrushProperty, next ? "PrimaryBrush" : "BorderLightBrush");
                iconBorder.SetResourceReference(Border.BackgroundProperty, next ? "SurfaceAccentBgBrush" : "CardAltBgBrush");
                iconText.SetResourceReference(TextBlock.ForegroundProperty, next ? "PrimaryBrush" : "TextMutedBrush");
                UpdateKpis();
            };

            card.Child = root;
            ModulesCardsHost.Children.Add(card);
        }
    }

    private static string GetModuleGlyph(string moduleCode) => moduleCode.ToUpperInvariant() switch
    {
        "EDTECH_CSCA" => "\uE7BE",
        "FASHION_RETAIL" => "\uE7B8",
        "HR_PAYROLL" => "\uE77B",
        "FINANCE_PRO" => "\uE9F9",
        "CRM" => "\uE716",
        _ => "\uE713"
    };

    private static void SelectComboByText(ComboBox combo, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    // ── Event Handlers ──

    private void PreviewField_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        UpdateLivePreview();
    }

    private void ColorPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            PrimaryColorBox.Text = hex;
            UpdateLivePreview();
        }
    }

    private void KpiModules_Click(object sender, MouseButtonEventArgs e)
        => SettingsTabControl.SelectedItem = TabModules;

    private void KpiBranches_Click(object sender, MouseButtonEventArgs e)
        => SettingsTabControl.SelectedItem = TabBranches;

    private async void RefreshAll_Click(object sender, RoutedEventArgs e)
        => await LoadAllAsync();

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManage) return;

        var name = CompanyNameBox.Text?.Trim() ?? string.Empty;
        var brand = BrandNameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("Tên pháp lý công ty không được để trống.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
            CompanyNameBox.Focus();
            return;
        }

        var timezone = (TimezoneCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Asia/Ho_Chi_Minh";
        var currency = (CurrencyCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "VND";
        var modulesPayload = _workingModules
            .Select(kv => new ApiClient.UpdateCompanyModulePayload(kv.Key, kv.Value))
            .ToList();

        var updated = await _apiClient.UpdateCompanySettingsAsync(
            name,
            string.IsNullOrWhiteSpace(brand) ? name : brand,
            TaxNumberBox.Text?.Trim(),
            AddressBox.Text?.Trim(),
            PhoneBox.Text?.Trim(),
            EmailBox.Text?.Trim(),
            WebsiteBox.Text?.Trim(),
            LogoUrlBox.Text?.Trim(),
            string.IsNullOrWhiteSpace(PrimaryColorBox.Text) ? "#4F46E5" : PrimaryColorBox.Text.Trim(),
            timezone,
            currency,
            InvoiceFooterBox.Text?.Trim(),
            modulesPayload);

        if (updated is null)
        {
            ShowOperationError("Lưu cấu hình công ty thất bại");
            return;
        }

        _settings = updated;
        BindSettingsForm();
        RenderModulesGrid();
        UpdateKpis();

        var enabledCodes = updated.Modules.Where(m => m.IsEnabled).Select(m => m.ModuleCode).ToList();
        _onSettingsSaved?.Invoke(enabledCodes, updated.BrandName);
        SetStatus("Đã lưu cấu hình công ty & cập nhật thanh phân hệ");
    }

    // ── Branch CRUD ──

    private async void CreateBranch_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManage) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var fields = BuildBranchFields(null);
        if (!PromptDialog.TryShow(owner, "Thêm chi nhánh mới", fields, out var values))
            return;

        var created = await _apiClient.CreateBranchAsync(
            values["code"],
            values["name"],
            values["address"],
            values["phone"],
            values["email"],
            values["manager"],
            string.Equals(values["isHq"], "true", StringComparison.OrdinalIgnoreCase),
            string.Equals(values["isActive"], "true", StringComparison.OrdinalIgnoreCase));

        if (created is null)
        {
            ShowOperationError("Tạo chi nhánh thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã tạo chi nhánh {created.Code} — {created.Name}");
    }

    private async void EditBranch_Click(object sender, RoutedEventArgs e)
        => await EditSelectedBranchAsync();

    private async void BranchesDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => await EditSelectedBranchAsync();

    private async Task EditSelectedBranchAsync()
    {
        if (_apiClient is null || !_canManage) return;
        if (BranchesDataGrid.SelectedItem is not ApiClient.BranchItem selected)
        {
            MessageBox.Show("Vui lòng chọn một chi nhánh để chỉnh sửa.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var fields = BuildBranchFields(selected);
        if (!PromptDialog.TryShow(owner, $"Sửa chi nhánh · {selected.Code}", fields, out var values))
            return;

        var updated = await _apiClient.UpdateBranchAsync(
            selected.Id,
            values["name"],
            values["address"],
            values["phone"],
            values["email"],
            values["manager"],
            string.Equals(values["isHq"], "true", StringComparison.OrdinalIgnoreCase),
            string.Equals(values["isActive"], "true", StringComparison.OrdinalIgnoreCase));

        if (updated is null)
        {
            ShowOperationError("Cập nhật chi nhánh thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã cập nhật chi nhánh {updated.Code}");
    }

    private async void DeleteBranch_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || !_canManage) return;
        if (BranchesDataGrid.SelectedItem is not ApiClient.BranchItem selected)
        {
            MessageBox.Show("Vui lòng chọn một chi nhánh để xóa.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"Bạn có chắc chắn muốn xóa chi nhánh '{selected.Code} — {selected.Name}'?",
            "Xác nhận xóa chi nhánh",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var deleted = await _apiClient.DeleteBranchAsync(selected.Id);
        if (!deleted)
        {
            ShowOperationError("Xóa chi nhánh thất bại");
            return;
        }

        await LoadAllAsync();
        SetStatus($"Đã xóa chi nhánh {selected.Code}");
    }

    private static PromptField[] BuildBranchFields(ApiClient.BranchItem? existing)
    {
        var yesNoOptions = new PromptOption[]
        {
            new("true", "Có"),
            new("false", "Không")
        };
        var activeOptions = new PromptOption[]
        {
            new("true", "Đang hoạt động"),
            new("false", "Tạm ngưng")
        };

        var list = new List<PromptField>();
        if (existing is null)
            list.Add(new("code", "Mã chi nhánh (ví dụ: HCM01) *", "", IsRequired: true));

        list.Add(new("name", "Tên chi nhánh / cơ sở *", existing?.Name ?? "", IsRequired: true));
        list.Add(new("address", "Địa chỉ", existing?.Address ?? "", IsRequired: false));
        list.Add(new("phone", "Số điện thoại", existing?.PhoneNumber ?? "", IsRequired: false));
        list.Add(new("email", "Email liên hệ", existing?.Email ?? "", IsRequired: false));
        list.Add(new("manager", "Người phụ trách / Quản lý", existing?.ManagerName ?? "", IsRequired: false));
        list.Add(new("isHq", "Đặt làm Trụ sở chính?", existing?.IsHeadquarters == true ? "true" : "false", IsRequired: true, Options: yesNoOptions));
        list.Add(new("isActive", "Trạng thái hoạt động", existing is null || existing.IsActive ? "true" : "false", IsRequired: true, Options: activeOptions));
        return list.ToArray();
    }

    private void SetStatus(string message, bool isError = false)
        => _statusCallback?.Invoke(message, isError);

    // ── Tab 4: SaaS Billing & VietQR ──

    private void BindBillingTab()
    {
        if (_billing is null) return;

        var sub = _billing.Subscription;
        var usage = _billing.Usage;
        var cfg = _billing.SePayConfig;

        BillingCurrentPlanText.Text = sub.PlanName;
        BillingStatusPill.Text = sub.StatusToneKey;
        BillingStatusPill.DisplayText = sub.StatusLabel;
        var cycleLabel = string.Equals(sub.BillingCycle, "Yearly", StringComparison.OrdinalIgnoreCase) ? "Theo năm" : "Theo tháng";
        BillingPeriodInfoText.Text = $"Chu kỳ: {cycleLabel} · Hết hạn: {sub.PeriodEndDisplay} ({Math.Max(0, sub.DaysRemaining).ToString(CultureInfo.InvariantCulture)} ngày còn lại)";

        var isPaidSePay = string.Equals(cfg.SePayTier, "Paid", StringComparison.OrdinalIgnoreCase);
        SePayTierBadgeText.Text = isPaidSePay
            ? $"SEPAY TRẢ PHÍ · TỰ ĐỘNG 24/7 ({cfg.BankCode} · {cfg.AccountNumber})"
            : $"SEPAY MIỄN PHÍ · HYBRID VIETQR + DUYỆT 1-CLICK ({cfg.BankCode} · {cfg.AccountNumber})";
        SePayModeHintText.Text = $"{cfg.ModeDescription}\n{cfg.UpgradeHint}";

        SetQuotaMeter(QuotaUsersValueText, QuotaUsersBar, usage.UsersUsed, usage.UsersLimit, "");
        SetQuotaMeter(QuotaEmployeesValueText, QuotaEmployeesBar, usage.EmployeesUsed, usage.EmployeesLimit, "");
        SetQuotaMeter(QuotaClassesValueText, QuotaClassesBar, usage.ClassesUsed, usage.ClassesLimit, "");
        SetQuotaMeter(QuotaStorageValueText, QuotaStorageBar, usage.StorageUsedMb, usage.StorageLimitMb, " MB");

        RenderPlansGrid();
        BillingInvoicesGrid.ItemsSource = _billing.Invoices;
    }

    private static void SetQuotaMeter(TextBlock label, ProgressBar bar, int used, int limit, string suffix)
    {
        var limitDisplay = limit <= 0 ? "Không giới hạn" : $"{limit.ToString(CultureInfo.InvariantCulture)}{suffix}";
        label.Text = $"{used.ToString(CultureInfo.InvariantCulture)} / {limitDisplay}";
        var pct = limit <= 0 ? 15d : Math.Min(100d, (used * 100d) / Math.Max(1, limit));
        bar.Value = pct;
        if (pct >= 100d)
            bar.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
        else if (pct >= 80d)
            bar.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
    }

    private void BillingCycle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RenderPlansGrid();
    }

    private void RenderPlansGrid()
    {
        if (PlansCardsHost is null || _billing is null) return;
        PlansCardsHost.Children.Clear();

        var isYearly = CycleYearlyRadio?.IsChecked == true;
        var vi = CultureInfo.GetCultureInfo("vi-VN");

        foreach (var plan in _billing.AvailablePlans)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(plan.IsCurrent ? 1.5 : 1),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 8, 4)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, plan.IsCurrent ? "PrimaryBrush" : "BorderLightBrush");

            var stack = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (plan.IsCurrent)
            {
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 2, 7, 2),
                    VerticalAlignment = VerticalAlignment.Center
                };
                badge.SetResourceReference(Border.BackgroundProperty, "SurfaceSuccessBgBrush");
                var badgeText = new TextBlock { Text = "Gói hiện tại", FontSize = 9.5, FontWeight = FontWeights.Bold };
                badgeText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceSuccessTextBrush");
                badge.Child = badgeText;
                DockPanel.SetDock(badge, Dock.Right);
                header.Children.Add(badge);
            }
            var title = new TextBlock { Text = plan.Name, FontSize = 13.5, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
            header.Children.Add(title);
            stack.Children.Add(header);

            var price = isYearly ? plan.YearlyPrice : plan.MonthlyPrice;
            var priceText = new TextBlock
            {
                Text = price <= 0m ? "0 đ" : $"{price.ToString("N0", vi)} đ",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 2, 0, 0)
            };
            priceText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryBrush");
            stack.Children.Add(priceText);

            var cycleNote = new TextBlock
            {
                Text = price <= 0m ? "Miễn phí vĩnh viễn" : (isYearly ? "/ năm (tiết kiệm 2 tháng)" : "/ tháng"),
                FontSize = 10.5,
                Margin = new Thickness(0, 1, 0, 8)
            };
            cycleNote.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            stack.Children.Add(cycleNote);

            AddPlanFeature(stack, $"• Tối đa {plan.MaxUsers.ToString(CultureInfo.InvariantCulture)} tài khoản");
            AddPlanFeature(stack, $"• Tối đa {plan.MaxEmployees.ToString(CultureInfo.InvariantCulture)} nhân sự");
            AddPlanFeature(stack, $"• Tối đa {plan.MaxClasses.ToString(CultureInfo.InvariantCulture)} lớp học CSCA");
            AddPlanFeature(stack, $"• Lưu trữ {(plan.MaxStorageMb >= 1024 ? $"{(plan.MaxStorageMb / 1024).ToString(CultureInfo.InvariantCulture)} GB" : $"{plan.MaxStorageMb.ToString(CultureInfo.InvariantCulture)} MB")}");
            AddPlanFeature(stack, $"• {plan.IncludedModules.Count.ToString(CultureInfo.InvariantCulture)} phân hệ ERP");

            var actionBtn = new Button
            {
                Content = plan.IsCurrent ? "Gia hạn gói này" : (price <= 0m ? "Chuyển sang Free" : "Nâng cấp (VietQR)"),
                Height = 32,
                Margin = new Thickness(0, 10, 0, 0),
                IsEnabled = _canManage,
                Tag = plan.Code
            };
            var styleKey = plan.IsCurrent ? "OutlineButton" : "PrimaryGradientButton";
            if (Application.Current.TryFindResource(styleKey) is Style btnStyle) actionBtn.Style = btnStyle;
            actionBtn.Click += async (_, _) => await CreateAndOpenInvoiceAsync(plan.Code);
            stack.Children.Add(actionBtn);

            card.Child = stack;
            PlansCardsHost.Children.Add(card);
        }
    }

    private static void AddPlanFeature(Panel parent, string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 1.5, 0, 1.5) };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        parent.Children.Add(tb);
    }

    private async Task CreateAndOpenInvoiceAsync(string planCode)
    {
        if (_apiClient is null || _billing is null) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var cycle = CycleYearlyRadio?.IsChecked == true ? "Yearly" : "Monthly";
        var invoice = await _apiClient.CreateBillingInvoiceAsync(planCode, cycle);
        if (invoice is null)
        {
            ShowOperationError("Tạo hóa đơn thất bại");
            return;
        }

        if (invoice.Amount > 0m)
        {
            SaasPaymentQrDialog.Show(owner, _apiClient, invoice, _billing.SePayConfig);
        }

        await LoadAllAsync();
        SetStatus($"Đã tạo hóa đơn {invoice.InvoiceNumber} cho gói {invoice.TargetPlanName}");
    }

    private async void OpenInvoiceQr_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || _billing is null) return;
        if (sender is not FrameworkElement { Tag: ApiClient.TenantInvoiceItem invoice }) return;
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        if (SaasPaymentQrDialog.Show(owner, _apiClient, invoice, _billing.SePayConfig))
        {
            await LoadAllAsync();
        }
    }

    // ── Tab 5: SuperAdmin Control Plane ──

    private void BindControlPlaneTab()
    {
        if (_controlPlane is null)
        {
            TabControlPlane.Visibility = Visibility.Collapsed;
            return;
        }

        TabControlPlane.Visibility = Visibility.Visible;
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        CpTotalTenantsText.Text = _controlPlane.TotalTenants.ToString(CultureInfo.InvariantCulture);
        CpActiveTenantsText.Text = $"{_controlPlane.ActiveTenants.ToString(CultureInfo.InvariantCulture)} / {_controlPlane.TrialingTenants.ToString(CultureInfo.InvariantCulture)}";
        CpRevenueText.Text = $"{_controlPlane.TotalRevenueVnd.ToString("N0", vi)} đ";
        CpPendingInvoicesText.Text = _controlPlane.PendingVerificationCount.ToString(CultureInfo.InvariantCulture);

        AdminTenantsGrid.ItemsSource = _controlPlane.Tenants;
        AdminPendingInvoicesGrid.ItemsSource = _controlPlane.PendingInvoices;
    }

    private async void AdminChangePlan_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || AdminTenantsGrid.SelectedItem is not ApiClient.AdminTenantOverviewItem tenant)
        {
            MessageBox.Show("Vui lòng chọn một doanh nghiệp trong danh sách.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var owner = Window.GetWindow(this);
        if (owner is null) return;

        var planOptions = new PromptOption[]
        {
            new("FREE", "Miễn phí (Free)"),
            new("STARTER", "Khởi nghiệp (Starter)"),
            new("PRO", "Chuyên nghiệp (Pro)"),
            new("ENTERPRISE", "Doanh nghiệp (Enterprise)")
        };
        var cycleOptions = new PromptOption[]
        {
            new("Monthly", "Theo tháng (30 ngày)"),
            new("Yearly", "Theo năm (365 ngày)")
        };
        var fields = new PromptField[]
        {
            new("plan", "Gói dịch vụ mới *", tenant.PlanCode, IsRequired: true, Options: planOptions),
            new("cycle", "Chu kỳ thanh toán *", tenant.BillingCycle, IsRequired: true, Options: cycleOptions),
            new("notes", "Ghi chú", "", IsRequired: false)
        };
        if (!PromptDialog.TryShow(owner, $"Đổi gói · {tenant.CompanyCode}", fields, out var values))
            return;

        var updated = await _apiClient.AdminChangeTenantPlanAsync(tenant.CompanyId, values["plan"], values["cycle"], notes: values["notes"]);
        if (updated is null)
        {
            ShowOperationError("Đổi gói thất bại");
            return;
        }
        await LoadAllAsync();
        SetStatus($"Đã đổi gói của {tenant.CompanyCode} sang {updated.PlanName}");
    }

    private async void AdminExtend30Days_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || AdminTenantsGrid.SelectedItem is not ApiClient.AdminTenantOverviewItem tenant)
        {
            MessageBox.Show("Vui lòng chọn một doanh nghiệp để gia hạn.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var updated = await _apiClient.AdminExtendSubscriptionAsync(tenant.CompanyId, 30, "Gia hạn nhanh +30 ngày từ Control Plane");
        if (updated is null)
        {
            ShowOperationError("Gia hạn thất bại");
            return;
        }
        await LoadAllAsync();
        SetStatus($"Đã gia hạn +30 ngày cho {tenant.CompanyCode} (đến {updated.PeriodEndDisplay})");
    }

    private async void AdminToggleSuspend_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || AdminTenantsGrid.SelectedItem is not ApiClient.AdminTenantOverviewItem tenant)
        {
            MessageBox.Show("Vui lòng chọn một doanh nghiệp.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var willSuspend = !string.Equals(tenant.SubscriptionStatus, "Suspended", StringComparison.OrdinalIgnoreCase);
        var confirm = MessageBox.Show(
            willSuspend
                ? $"Chuyển doanh nghiệp '{tenant.CompanyName}' sang chế độ Tạm khóa (Chỉ xem / Read-Only)?"
                : $"Kích hoạt lại đầy đủ quyền ghi cho doanh nghiệp '{tenant.CompanyName}'?",
            "Xác nhận trạng thái doanh nghiệp",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var updated = await _apiClient.AdminSuspendTenantAsync(tenant.CompanyId, willSuspend, willSuspend ? "Tạm khóa từ SuperAdmin Control Plane" : "Mở khóa lại từ Control Plane");
        if (updated is null)
        {
            ShowOperationError("Cập nhật trạng thái thất bại");
            return;
        }
        await LoadAllAsync();
        SetStatus(willSuspend ? $"Đã tạm khóa (Read-Only) {tenant.CompanyCode}" : $"Đã mở lại {tenant.CompanyCode}");
    }

    private async void AdminMarkInvoicePaid_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || sender is not FrameworkElement { Tag: ApiClient.AdminPendingInvoiceItem inv }) return;

        var confirm = MessageBox.Show(
            $"Xác nhận đã nhận {inv.AmountDisplay} cho hóa đơn {inv.InvoiceNumber} của '{inv.CompanyName}'?\n\nHệ thống sẽ tự động kích hoạt gói {inv.TargetPlanCode} ngay lập tức.",
            "Duyệt thanh toán chuyển khoản (SePay Free)",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var paid = await _apiClient.AdminMarkInvoicePaidAsync(inv.InvoiceId, "Admin đã kiểm tra sao kê & duyệt 1-click");
        if (paid is null)
        {
            ShowOperationError("Duyệt hóa đơn thất bại");
            return;
        }
        await LoadAllAsync();
        SetStatus($"Đã duyệt hóa đơn {paid.InvoiceNumber} & kích hoạt gói {paid.TargetPlanCode}");
    }

    private void ShowOperationError(string title)
    {
        var detail = _apiClient?.LastManagementOperationError ?? _apiClient?.TakeLastApiError() ?? "Đã xảy ra lỗi khi gọi máy chủ.";
        SetStatus($"{title}: {detail}", isError: true);
        MessageBox.Show(detail, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
