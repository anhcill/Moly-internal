using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace InternalManagement.Desktop.Services;

public sealed record EmployeeDialogOption(Guid? Id, string Label);

public sealed record EmployeeDialogResult(
    string EmployeeCode,
    string FullName,
    string Email,
    string? Phone,
    string? Position,
    decimal BaseSalary,
    Guid? DepartmentId,
    Guid? BusinessUnitId,
    DateTime? JoinedDate,
    string Status,
    int EmploymentType,
    int? PartTimeCalculationMethod,
    decimal? PartTimeUnitRate,
    string? CvUrlOrPath,
    string? ProfessionalSummary,
    string? Skills,
    string? Experience,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder);

public static class EmployeeDialog
{
    private static readonly HttpClient PreviewQrHttpClient = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    private sealed record BankComboEntry(string Code, string Label, string StorageName);

    public static bool TryShow(
        Window owner,
        string segmentName,
        IReadOnlyList<EmployeeDialogOption> businessUnits,
        IReadOnlyList<EmployeeDialogOption> departments,
        out EmployeeDialogResult? result,
        ApiClient.EmployeeItem? employee = null,
        ApiClient.EmployeePaymentDetails? paymentDetails = null,
        string? defaultEmployeeCode = null)
    {
        result = null;
        EmployeeDialogResult? submitted = null;
        var editing = employee is not null;
        var dialog = new Window
        {
            Owner = owner,
            Title = editing ? "Sửa hồ sơ nhân sự" : "Thêm nhân sự",
            Width = 940,
            Height = Math.Min(750, Math.Max(520, SystemParameters.WorkArea.Height - 24)),
            MinWidth = 760,
            MinHeight = 480,
            MaxHeight = Math.Max(540, SystemParameters.WorkArea.Height - 20),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResizeWithGrip,
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "CardBgBrush");
        ThemeService.SetWindowDarkMode(dialog, ThemeService.Instance.IsDark);

        var root = new StackPanel();

        // ── Section 1: Identity & Contact ──
        var identitySection = DialogChrome.CreateSectionCard(
            root,
            "1. Thông tin định danh & liên hệ",
            "Mã nhân viên tự động tăng; chọn chức vụ để gợi ý hình thức trả công.");
        var identity = TwoColumns(identitySection);
        var initialCode = employee?.EmployeeCode ?? defaultEmployeeCode;
        var code = TextField(identity.Left, editing ? "Mã nhân viên *" : "Mã nhân viên (tự động tăng, có thể sửa)", initialCode, editing);
        var name = TextField(identity.Right, "Họ và tên *", employee?.FullName);

        var contact = TwoColumns(identitySection);
        var email = TextField(contact.Left, "Email *", employee?.Email);
        var phone = TextField(contact.Right, "Số điện thoại", employee?.Phone);

        var job = TwoColumns(identitySection);
        var isFashionSegment = segmentName.Contains("Thời trang", StringComparison.OrdinalIgnoreCase);
        var positionPresets = isFashionSegment
            ? new[] { "Thiết kế thời trang", "Quản lý kho", "Nhân viên bán hàng / CSKH", "Sản xuất / Gia công", "Marketing", "Kế toán / Hành chính", "Quản lý vận hành" }
            : new[] { "Giảng viên CSCA", "Trợ giảng CSCA", "Quản lý lớp học", "Tư vấn tuyển sinh", "Chuyên viên nội dung", "Marketing", "Kế toán / Hành chính", "Quản trị hệ thống" };
        var position = EditableComboField(job.Left, "Vị trí / chức vụ (chọn nhanh hoặc gõ)", positionPresets, employee?.Position);
        var joined = DateField(job.Right, "Ngày vào làm", employee?.JoinedDate ?? DateTime.Today);

        var assignment = TwoColumns(identitySection);
        var bu = ComboField(assignment.Left, "Đơn vị kinh doanh *", businessUnits, employee?.BusinessUnitId);
        var dept = ComboField(assignment.Right, "Phòng ban", departments, employee?.DepartmentId);

        // ── Section 2: Compensation & SePay Bank Account ──
        var paySection = DialogChrome.CreateSectionCard(
            root,
            "2. Hình thức trả công & tài khoản ngân hàng (đồng bộ SePay VietQR)",
            "Chọn ngân hàng chuẩn SePay và nhập STK một lần — tự động đồng bộ sang bảng lương và mã QR chuyển khoản giáo viên.");
        var compensation = TwoColumns(paySection);
        Label(compensation.Left, "Hình thức trả công *");
        var employmentType = new ComboBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 8, 8),
            ItemsSource = new[]
            {
                new KeyValuePair<int, string>(0, "Lương tháng — nhân sự chính thức"),
                new KeyValuePair<int, string>(1, "Bán thời gian / cộng tác viên")
            },
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            SelectedValue = employee?.EmploymentType ?? 0
        };
        compensation.Left.Children.Add(employmentType);

        var salaryPanel = new StackPanel();
        var fullTimePanel = new StackPanel();
        var baseSalary = TextField(fullTimePanel, "Lương cơ bản theo tháng *", employee?.BaseSalary.ToString(CultureInfo.InvariantCulture) ?? "0");
        PromptDialog.AttachCurrencyFormatting(baseSalary);
        baseSalary.Text = employee?.BaseSalary.ToString("N0", ViCulture) ?? "0";
        salaryPanel.Children.Add(fullTimePanel);

        var partTimePanel = new StackPanel { Visibility = Visibility.Collapsed };
        var partRow = TwoColumns(partTimePanel);
        var method = ComboField(partRow.Left, "Đơn vị tính *", new[]
        {
            new EmployeeDialogOption(Guid.Empty, "Theo giờ"),
            new EmployeeDialogOption(Guid.Parse("00000000-0000-0000-0000-000000000001"), "Theo ca"),
            new EmployeeDialogOption(Guid.Parse("00000000-0000-0000-0000-000000000002"), "Theo đầu việc / đề / dự án / sale / marketing")
        }, employee?.PartTimeCalculationMethod switch
        {
            1 => Guid.Parse("00000000-0000-0000-0000-000000000001"),
            2 => Guid.Parse("00000000-0000-0000-0000-000000000002"),
            _ => Guid.Empty
        });
        var unitRate = TextField(partRow.Right, "Đơn giá (đồng/giờ hoặc ca) *", employee?.PartTimeUnitRate?.ToString(CultureInfo.InvariantCulture) ?? "0");
        PromptDialog.AttachCurrencyFormatting(unitRate);
        unitRate.Text = employee?.PartTimeUnitRate?.ToString("N0", ViCulture) ?? "0";

        // Quick hourly rate chips
        var rateChips = new WrapPanel { Margin = new Thickness(0, -2, 0, 6) };
        foreach (var presetRate in new[] { 150_000m, 200_000m, 250_000m, 300_000m, 350_000m, 400_000m })
        {
            var chip = new Button
            {
                Content = $"{presetRate / 1000m:0}k",
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 5, 4),
                FontSize = 11,
                Style = Application.Current.TryFindResource("OutlineButton") as Style
            };
            var captured = presetRate;
            chip.Click += (_, _) => unitRate.Text = captured.ToString("N0", ViCulture);
            rateChips.Children.Add(chip);
        }
        partRow.Right.Children.Add(rateChips);

        partTimePanel.Children.Add(new TextBlock
        {
            Text = "Theo giờ: buổi học đã tạo × số giờ mỗi buổi × đơn giá; có thể sửa giờ thực dạy bằng chấm công theo ngày.",
            FontSize = 10.5,
            Foreground = Brush("#64748B"),
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap
        });
        salaryPanel.Children.Add(partTimePanel);
        compensation.Right.Children.Add(salaryPanel);

        // ── Bank Picker (SePay VietQR synchronized) ──
        var bankEntries = new List<BankComboEntry>
        {
            new(string.Empty, "-- Chưa chọn ngân hàng --", string.Empty)
        };
        bankEntries.AddRange(SePayVietQrHelper.SupportedBanks
            .Select(b => new BankComboEntry(b.Code, b.Label, b.Label)));

        var existingBankRaw = paymentDetails?.BankName?.Trim();
        var matchedExistingBank = SePayVietQrHelper.FindBank(existingBankRaw);
        BankComboEntry? initialBankEntry = matchedExistingBank is not null
            ? bankEntries.FirstOrDefault(x => string.Equals(x.Code, matchedExistingBank.Code, StringComparison.OrdinalIgnoreCase))
            : null;
        if (initialBankEntry is null && !string.IsNullOrWhiteSpace(existingBankRaw))
        {
            var customCode = SePayVietQrHelper.ResolveBankCode(existingBankRaw) ?? string.Empty;
            initialBankEntry = new BankComboEntry(customCode, existingBankRaw, existingBankRaw);
            bankEntries.Insert(1, initialBankEntry);
        }

        var payment = ThreeColumns(paySection);
        Label(payment.Left, "Ngân hàng nhận lương (chuẩn SePay)");
        var bankCombo = new ComboBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 8),
            ItemsSource = bankEntries,
            DisplayMemberPath = nameof(BankComboEntry.Label),
            IsTextSearchEnabled = true,
            VerticalContentAlignment = VerticalAlignment.Center,
            SelectedItem = initialBankEntry ?? bankEntries[0],
            ToolTip = "Chọn ngân hàng trong danh sách SePay để tự sinh mã VietQR khi chuyển lương"
        };
        payment.Left.Children.Add(bankCombo);

        var bankAccountNumber = TextField(
            payment.Center,
            "Số tài khoản (6–34 ký tự số/chữ)",
            SePayVietQrHelper.SanitizeAccountNumber(paymentDetails?.BankAccountNumber));

        Label(payment.Right, "Tên chủ tài khoản (tự điền không dấu)");
        var holderGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        holderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        holderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var bankAccountHolder = NewTextBox(paymentDetails?.BankAccountHolder);
        var autoHolderBtn = new Button
        {
            Content = "↻",
            Width = 34,
            Height = 34,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "Tự động điền tên chủ tài khoản IN HOA KHÔNG DẤU theo Họ và tên",
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        Grid.SetColumn(bankAccountHolder, 0);
        Grid.SetColumn(autoHolderBtn, 1);
        holderGrid.Children.Add(bankAccountHolder);
        holderGrid.Children.Add(autoHolderBtn);
        payment.Right.Children.Add(holderGrid);

        // Live SePay VietQR verification strip
        var bankSyncStrip = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 2)
        };
        var bankSyncDock = new DockPanel();
        var previewQrBtn = new Button
        {
            Content = "Xem thử QR SePay",
            Height = 26,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 11,
            Visibility = Visibility.Collapsed,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        DockPanel.SetDock(previewQrBtn, Dock.Right);
        var bankSyncStatusText = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        bankSyncDock.Children.Add(previewQrBtn);
        bankSyncDock.Children.Add(bankSyncStatusText);
        bankSyncStrip.Child = bankSyncDock;
        paySection.Children.Add(bankSyncStrip);

        // ── Section 3: CV & Profile ──
        var cvSection = DialogChrome.CreateSectionCard(
            root,
            "3. Hồ sơ năng lực & CV",
            "Đính kèm tệp CV hoặc liên kết trực tuyến cùng tóm tắt chuyên môn.");
        Label(cvSection, "CV (đường dẫn tệp hoặc liên kết)");
        var cvGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        cvGrid.ColumnDefinitions.Add(new ColumnDefinition());
        cvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var cv = NewTextBox(employee?.CvUrlOrPath);
        var browse = new Button
        {
            Content = "Chọn tệp CV",
            Height = 34,
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(12, 0, 12, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        browse.Click += (_, _) =>
        {
            var picker = new OpenFileDialog
            {
                Title = "Chọn CV nhân sự",
                Filter = "CV (*.pdf;*.doc;*.docx)|*.pdf;*.doc;*.docx|Tất cả tệp (*.*)|*.*"
            };
            if (picker.ShowDialog(dialog) == true) cv.Text = picker.FileName;
        };
        Grid.SetColumn(browse, 1);
        cvGrid.Children.Add(cv);
        cvGrid.Children.Add(browse);
        cvSection.Children.Add(cvGrid);

        var notes = ThreeColumns(cvSection);
        var summary = TextArea(notes.Left, "Tóm tắt chuyên môn", employee?.ProfessionalSummary);
        var skills = TextArea(notes.Center, "Kỹ năng", employee?.Skills);
        var experience = TextArea(notes.Right, "Kinh nghiệm", employee?.Experience);

        // ── Smart Interactive Wiring ──
        var holderEditedManually = !string.IsNullOrWhiteSpace(paymentDetails?.BankAccountHolder);
        var employmentEditedManually = editing;
        var suppressAuto = false;

        BankComboEntry? SelectedBank() => bankCombo.SelectedItem as BankComboEntry;
        string SelectedBankStorage() => SelectedBank()?.StorageName ?? string.Empty;
        string SelectedBankCode() => SelectedBank()?.Code ?? string.Empty;

        void TryAutoFillHolder(bool force = false)
        {
            if (!force && holderEditedManually) return;
            var hasBankInput = !string.IsNullOrWhiteSpace(SelectedBankStorage()) || !string.IsNullOrWhiteSpace(bankAccountNumber.Text);
            if (!force && !hasBankInput) return;

            var formatted = SePayVietQrHelper.FormatAccountHolder(name.Text);
            if (string.IsNullOrWhiteSpace(formatted)) return;

            suppressAuto = true;
            try { bankAccountHolder.Text = formatted; }
            finally { suppressAuto = false; }
        }

        void UpdateBankSyncStatus()
        {
            var bankStorage = SelectedBankStorage();
            var bankCode = SelectedBankCode();
            var cleanAcc = SePayVietQrHelper.SanitizeAccountNumber(bankAccountNumber.Text).ToUpperInvariant();
            var holder = bankAccountHolder.Text.Trim();

            if (string.IsNullOrWhiteSpace(bankStorage) && string.IsNullOrWhiteSpace(cleanAcc) && string.IsNullOrWhiteSpace(holder))
            {
                bankSyncStrip.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
                bankSyncStrip.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");
                bankSyncStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                bankSyncStatusText.Text = "ℹ Chưa khai báo ngân hàng — khi chọn ngân hàng và nhập STK, hệ thống sẽ tự điền tên chủ TK và đồng bộ sang mục trả lương SePay.";
                previewQrBtn.Visibility = Visibility.Collapsed;
                return;
            }

            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(bankStorage)) missing.Add("ngân hàng");
            if (cleanAcc.Length < 6 || cleanAcc.Length > 34) missing.Add("số tài khoản hợp lệ (6–34 ký tự)");
            if (string.IsNullOrWhiteSpace(holder)) missing.Add("tên chủ tài khoản");

            if (missing.Count > 0)
            {
                bankSyncStrip.SetResourceReference(Border.BackgroundProperty, "SurfaceWarningBgBrush");
                bankSyncStrip.SetResourceReference(Border.BorderBrushProperty, "SurfaceWarningBorderBrush");
                bankSyncStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceWarningTextBrush");
                bankSyncStatusText.Text = $"⚠ Cần bổ sung {string.Join(", ", missing)} để lưu và đồng bộ chuyển lương SePay.";
                previewQrBtn.Visibility = Visibility.Collapsed;
                return;
            }

            bankSyncStrip.SetResourceReference(Border.BackgroundProperty, "SurfaceSuccessBgBrush");
            bankSyncStrip.SetResourceReference(Border.BorderBrushProperty, "SurfaceSuccessBorderBrush");
            bankSyncStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceSuccessTextBrush");
            bankSyncStatusText.Text = !string.IsNullOrWhiteSpace(bankCode)
                ? $"✓ Chuẩn SePay VietQR ({bankCode} · {cleanAcc} · {holder}) — tự động lấy khi mở màn Trả lương giáo viên."
                : $"✓ Đã đủ thông tin chuyển khoản ({bankStorage} · {cleanAcc} · {holder}).";
            previewQrBtn.Visibility = !string.IsNullOrWhiteSpace(bankCode) ? Visibility.Visible : Visibility.Collapsed;
        }

        name.TextChanged += (_, _) =>
        {
            if (suppressAuto) return;
            TryAutoFillHolder();
            UpdateBankSyncStatus();
        };

        bankCombo.SelectionChanged += (_, _) =>
        {
            if (suppressAuto) return;
            TryAutoFillHolder();
            UpdateBankSyncStatus();
        };

        bankAccountNumber.TextChanged += (_, _) =>
        {
            if (suppressAuto) return;
            TryAutoFillHolder();
            UpdateBankSyncStatus();
        };

        bankAccountNumber.LostFocus += (_, _) =>
        {
            var sanitized = SePayVietQrHelper.SanitizeAccountNumber(bankAccountNumber.Text).ToUpperInvariant();
            if (!string.Equals(bankAccountNumber.Text, sanitized, StringComparison.Ordinal))
            {
                suppressAuto = true;
                try { bankAccountNumber.Text = sanitized; }
                finally { suppressAuto = false; }
            }
            UpdateBankSyncStatus();
        };

        bankAccountHolder.TextChanged += (_, _) =>
        {
            if (suppressAuto) return;
            holderEditedManually = !string.IsNullOrWhiteSpace(bankAccountHolder.Text);
            UpdateBankSyncStatus();
        };

        autoHolderBtn.Click += (_, _) =>
        {
            holderEditedManually = false;
            TryAutoFillHolder(force: true);
            UpdateBankSyncStatus();
        };

        previewQrBtn.Click += async (_, _) =>
        {
            var bankCode = SelectedBankCode();
            var acc = SePayVietQrHelper.SanitizeAccountNumber(bankAccountNumber.Text).ToUpperInvariant();
            var holder = bankAccountHolder.Text.Trim();
            if (string.IsNullOrWhiteSpace(bankCode) || acc.Length < 6) return;
            await ShowSePayQrPreviewDialogAsync(dialog, bankCode, SelectedBankStorage(), acc, holder);
        };

        void SyncEmploymentPanels()
        {
            var isPartTime = (int?)employmentType.SelectedValue == 1;
            fullTimePanel.Visibility = isPartTime ? Visibility.Collapsed : Visibility.Visible;
            partTimePanel.Visibility = isPartTime ? Visibility.Visible : Visibility.Collapsed;
        }

        employmentType.SelectionChanged += (_, _) =>
        {
            if (!suppressAuto) employmentEditedManually = true;
            SyncEmploymentPanels();
        };
        SyncEmploymentPanels();

        position.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (editing || employmentEditedManually) return;
            var pos = (position.Text ?? string.Empty).Trim().ToLowerInvariant();
            if (pos.Contains("giảng viên") || pos.Contains("giáo viên") || pos.Contains("trợ giảng"))
            {
                suppressAuto = true;
                try { employmentType.SelectedValue = 1; }
                finally { suppressAuto = false; }
                SyncEmploymentPanels();
            }
        }));

        method.SelectionChanged += (_, _) =>
            partRow.Right.Visibility = (method.SelectedItem as EmployeeDialogOption)?.Id ==
                Guid.Parse("00000000-0000-0000-0000-000000000002")
                ? Visibility.Collapsed : Visibility.Visible;
        partRow.Right.Visibility = employee?.PartTimeCalculationMethod == 2
            ? Visibility.Collapsed : Visibility.Visible;

        UpdateBankSyncStatus();

        // ── Footer Buttons ──
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var cancel = new Button
        {
            Content = "Hủy",
            Width = 90,
            Height = 34,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        var save = new Button
        {
            Content = editing ? "Lưu thay đổi" : "Tạo nhân sự",
            Width = 136,
            Height = 34,
            Style = Application.Current.TryFindResource("PrimaryGradientButton") as Style
        };
        cancel.Click += (_, _) => dialog.DialogResult = false;
        save.Click += (_, _) =>
        {
            if ((editing && string.IsNullOrWhiteSpace(code.Text)) || string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(email.Text))
            {
                Warn("Vui lòng nhập họ tên và email hợp lệ.");
                return;
            }

            var isPart = (int?)employmentType.SelectedValue == 1;
            var selectedMethod = method.SelectedItem as EmployeeDialogOption;
            var isOutput = isPart && selectedMethod?.Id == Guid.Parse("00000000-0000-0000-0000-000000000002");
            decimal payValue = 0;
            if (!isOutput && (!TryParseMoney(isPart ? unitRate.Text : baseSalary.Text, out payValue) || payValue < 0))
            {
                Warn(isPart ? "Đơn giá theo giờ/ca chưa hợp lệ." : "Lương cơ bản chưa hợp lệ.");
                return;
            }

            var bankStorage = SelectedBankStorage();
            var cleanAccount = SePayVietQrHelper.SanitizeAccountNumber(bankAccountNumber.Text).ToUpperInvariant();
            var cleanHolder = bankAccountHolder.Text.Trim();
            if (!string.IsNullOrWhiteSpace(bankStorage) && !string.IsNullOrWhiteSpace(cleanAccount) && string.IsNullOrWhiteSpace(cleanHolder))
            {
                cleanHolder = SePayVietQrHelper.FormatAccountHolder(name.Text);
            }

            var hasAnyBank = !string.IsNullOrWhiteSpace(bankStorage)
                || !string.IsNullOrWhiteSpace(cleanAccount)
                || !string.IsNullOrWhiteSpace(cleanHolder);
            if (hasAnyBank)
            {
                if (string.IsNullOrWhiteSpace(bankStorage) || string.IsNullOrWhiteSpace(cleanAccount) || string.IsNullOrWhiteSpace(cleanHolder))
                {
                    Warn("Khi khai báo chuyển khoản, cần chọn ngân hàng, nhập số tài khoản và tên chủ tài khoản.");
                    return;
                }
                if (cleanAccount.Length is < 6 or > 34)
                {
                    Warn("Số tài khoản ngân hàng phải từ 6 đến 34 ký tự số/chữ.");
                    bankAccountNumber.Focus();
                    return;
                }
            }

            if (bu.SelectedItem is not EmployeeDialogOption selectedBu || !selectedBu.Id.HasValue)
            {
                Warn("Vui lòng chọn đơn vị kinh doanh thuộc mảng hiện tại.");
                return;
            }

            var partMethod = isOutput ? 2 :
                isPart && selectedMethod?.Id == Guid.Parse("00000000-0000-0000-0000-000000000001") ? 1 :
                isPart ? 0 : (int?)null;
            submitted = new EmployeeDialogResult(
                code.Text.Trim(), name.Text.Trim(), email.Text.Trim(), Null(phone.Text), Null(position.Text),
                isPart ? 0 : payValue,
                (dept.SelectedItem as EmployeeDialogOption)?.Id,
                selectedBu.Id,
                joined.SelectedDate,
                employee?.Status ?? "Active",
                isPart ? 1 : 0,
                partMethod,
                isPart && !isOutput ? payValue : null,
                Null(cv.Text), Null(summary.Text), Null(skills.Text), Null(experience.Text),
                Null(bankStorage), Null(cleanAccount), Null(cleanHolder));
            dialog.DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DialogChrome.BuildModalShell(
            dialog,
            editing ? "Sửa hồ sơ nhân sự" : "Tạo hồ sơ nhân sự mới",
            $"Mảng: {segmentName}. Thông tin ngân hàng tự động đồng bộ sang Trả lương SePay.",
            "\uE77B",
            root,
            buttons);
        var accepted = dialog.ShowDialog() == true && submitted is not null;
        result = submitted;
        return accepted;

        void Warn(string message) => MessageBox.Show(dialog, message, "Thông tin chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static async Task ShowSePayQrPreviewDialogAsync(
        Window owner,
        string bankCode,
        string bankLabel,
        string accountNumber,
        string accountHolder)
    {
        var preview = new Window
        {
            Owner = owner,
            Title = "Kiểm tra VietQR SePay",
            Width = 360,
            Height = 440,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        preview.SetResourceReference(Window.BackgroundProperty, "CardBgBrush");
        ThemeService.SetWindowDarkMode(preview, ThemeService.Instance.IsDark);

        var stack = new StackPanel { Margin = new Thickness(18), HorizontalAlignment = HorizontalAlignment.Center };
        var frame = new Border
        {
            Width = 230,
            Height = 230,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var grid = new Grid();
        var img = new Image { Stretch = Stretch.Uniform };
        var loading = new TextBlock
        {
            Text = "Đang tải mã VietQR SePay...",
            FontSize = 11.5,
            Foreground = Brushes.SlateGray,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(img);
        grid.Children.Add(loading);
        frame.Child = grid;
        stack.Children.Add(frame);

        var info = new TextBlock
        {
            Text = $"{bankLabel}\nSTK: {accountNumber}\nChủ TK: {accountHolder}",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        info.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        stack.Children.Add(info);

        var closeBtn = new Button
        {
            Content = "Đóng",
            Width = 100,
            Height = 34,
            IsCancel = true,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        stack.Children.Add(closeBtn);
        preview.Content = stack;

        preview.Loaded += async (_, _) =>
        {
            try
            {
                var url = SePayVietQrHelper.BuildQrImageUrl(bankCode, accountNumber, 0m, "KIEM TRA TAI KHOAN MOLY");
                var bytes = await PreviewQrHttpClient.GetByteArrayAsync(url);
                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                img.Source = bmp;
                loading.Visibility = Visibility.Collapsed;
            }
            catch
            {
                loading.Text = "Không tải được ảnh QR SePay.\nKiểm tra kết nối mạng.";
            }
        };

        preview.ShowDialog();
        await Task.CompletedTask;
    }

    private static (StackPanel Left, StackPanel Right) TwoColumns(Panel parent)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var right = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        parent.Children.Add(grid);
        return (left, right);
    }

    private static (StackPanel Left, StackPanel Center, StackPanel Right) ThreeColumns(Panel parent)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        var center = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
        var right = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        Grid.SetColumn(center, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(center);
        grid.Children.Add(right);
        parent.Children.Add(grid);
        return (left, center, right);
    }

    private static TextBox TextField(Panel parent, string label, string? value, bool readOnly = false)
    {
        Label(parent, label);
        var box = NewTextBox(value);
        box.IsReadOnly = readOnly;
        box.Margin = new Thickness(0, 0, 0, 8);
        parent.Children.Add(box);
        return box;
    }

    private static ComboBox EditableComboField(Panel parent, string label, IReadOnlyList<string> presets, string? initial)
    {
        Label(parent, label);
        var combo = new ComboBox
        {
            Height = 34,
            IsEditable = true,
            ItemsSource = presets,
            Text = initial ?? string.Empty,
            Margin = new Thickness(0, 0, 0, 8),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        parent.Children.Add(combo);
        return combo;
    }

    private static TextBox TextArea(Panel parent, string label, string? value)
    {
        Label(parent, label);
        var box = NewTextBox(value);
        box.Height = 104;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        box.Padding = new Thickness(10, 8, 10, 8);
        box.Margin = new Thickness(0, 0, 0, 8);
        parent.Children.Add(box);
        return box;
    }

    private static DatePicker DateField(Panel parent, string label, DateTime? value)
    {
        Label(parent, label);
        var picker = new DatePicker { Height = 34, SelectedDate = value, Margin = new Thickness(0, 0, 0, 8) };
        parent.Children.Add(picker);
        return picker;
    }

    private static ComboBox ComboField(Panel parent, string label, IReadOnlyList<EmployeeDialogOption> options, Guid? selectedId)
    {
        Label(parent, label);
        var combo = new ComboBox
        {
            Height = 34,
            ItemsSource = options,
            DisplayMemberPath = nameof(EmployeeDialogOption.Label),
            Margin = new Thickness(0, 0, 0, 8)
        };
        combo.SelectedItem = options.FirstOrDefault(x => x.Id == selectedId) ?? (options.Count > 0 ? options[0] : null);
        parent.Children.Add(combo);
        return combo;
    }

    private static void Label(Panel parent, string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        parent.Children.Add(label);
    }

    private static TextBox NewTextBox(string? value) => new()
    {
        Text = value ?? string.Empty,
        Height = 34,
        Padding = new Thickness(10, 5, 10, 5),
        Style = Application.Current.TryFindResource("ModernTextBox") as Style
    };

    private static SolidColorBrush Brush(string value) => (SolidColorBrush)new BrushConverter().ConvertFromString(value)!;
    private static string? Null(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryParseMoney(string value, out decimal result)
        => decimal.TryParse(value, NumberStyles.Number, ViCulture, out result)
           || decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out result)
           || decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
}
