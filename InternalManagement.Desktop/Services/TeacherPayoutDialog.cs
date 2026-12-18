using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace InternalManagement.Desktop.Services;

public sealed record TeacherPayoutDraft(
    decimal CashAmount,
    decimal ApplyAdvanceAmount,
    decimal BonusAmount,
    decimal DeductionAmount,
    DateTime PaidDate,
    string PaymentMethod,
    string? TransferReference,
    string PeriodLabel,
    string Notes,
    string? ProofFilePath,
    bool OpenPayslipAfterSave,
    IReadOnlyList<long>? TargetClassLmsIds = null);

public static partial class TeacherPayoutDialog
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    public static bool TryShow(
        Window? owner,
        ApiClient.FinanceTeacherCostItem teacher,
        DateTime fromMonth,
        out TeacherPayoutDraft draft,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem>? sessions = null,
        IReadOnlyCollection<long>? preselectedClassLmsIds = null,
        ApiClient? apiClient = null)
    {
        draft = null!;
        string? selectedProofPath = null;
        TeacherPayoutDraft? submitted = null;

        var dialog = new Window
        {
            Title = $"Chuyển lương giáo viên · {teacher.TeacherName}",
            Width = 820,
            MinWidth = 720,
            MaxHeight = Math.Max(680, SystemParameters.WorkArea.Height - 40),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            Background = ThemeService.GetBrush("CardBgBrush", "#FFFFFF"),
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B")
        };

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

        // Header banner with teacher bank info
        var headerCard = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftInfo = new StackPanel();
        leftInfo.Children.Add(new TextBlock
        {
            Text = teacher.TeacherName,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#0F172A")
        });
        var idParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(teacher.EmployeeCode)) idParts.Add($"Mã NV: {teacher.EmployeeCode}");
        if (teacher.TeacherLmsId.HasValue) idParts.Add($"LMS #{teacher.TeacherLmsId.Value}");
        idParts.Add($"Khối lượng: {teacher.SessionsSummaryDisplay}");
        leftInfo.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", idParts),
            FontSize = 11.5,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(leftInfo, 0);
        headerGrid.Children.Add(leftInfo);

        var bankPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var currentBankAccountForCopy = teacher.BankAccountNumber;
        var hasBank = !string.IsNullOrWhiteSpace(teacher.BankAccountNumber);
        var headerBankSummaryText = new TextBlock
        {
            Text = hasBank ? $"{teacher.BankName ?? "Ngân hàng"} · {teacher.BankAccountNumber}" : "Chưa cập nhật số tài khoản NH",
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = hasBank
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : ThemeService.GetBrush("TextMutedBrush", "#94A3B8")
        };
        bankPanel.Children.Add(headerBankSummaryText);

        var headerBankHolderText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(teacher.BankAccountHolder) ? string.Empty : $"Chủ TK: {teacher.BankAccountHolder}",
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            Visibility = string.IsNullOrWhiteSpace(teacher.BankAccountHolder) ? Visibility.Collapsed : Visibility.Visible
        };
        bankPanel.Children.Add(headerBankHolderText);

        var copyBankBtn = new Button
        {
            Content = "Sao chép STK",
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            FontSize = 10.5,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = hasBank ? Visibility.Visible : Visibility.Collapsed,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        copyBankBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(currentBankAccountForCopy))
                try { Clipboard.SetText(currentBankAccountForCopy); } catch { }
        };
        bankPanel.Children.Add(copyBankBtn);

        void UpdateHeaderBankSummary(string? bankName, string? accountNumber, string? accountHolder)
        {
            var cleanAcc = SePayVietQrHelper.SanitizeAccountNumber(accountNumber);
            var ready = !string.IsNullOrWhiteSpace(cleanAcc);
            currentBankAccountForCopy = cleanAcc;
            headerBankSummaryText.Text = ready
                ? $"{(string.IsNullOrWhiteSpace(bankName) ? "Ngân hàng" : bankName)} · {cleanAcc}"
                : "Chưa cập nhật số tài khoản NH";
            headerBankSummaryText.Foreground = ready
                ? ThemeService.GetBrush("PrimaryBrush", "#2563EB")
                : ThemeService.GetBrush("TextMutedBrush", "#94A3B8");
            headerBankHolderText.Text = string.IsNullOrWhiteSpace(accountHolder) ? string.Empty : $"Chủ TK: {accountHolder}";
            headerBankHolderText.Visibility = string.IsNullOrWhiteSpace(accountHolder) ? Visibility.Collapsed : Visibility.Visible;
            copyBankBtn.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        }
        Grid.SetColumn(bankPanel, 1);
        headerGrid.Children.Add(bankPanel);
        headerCard.Child = headerGrid;
        root.Children.Add(headerCard);

        // Live Settlement Summary Strip (4 KPI cells)
        var summaryGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++)
            summaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var grossValueText = CreateMetricCard(summaryGrid, 0, "CÔNG BUỔI ĐÃ DẠY", Money(teacher.GrossEarnedAmount), "#0F172A");
        var netValueText = CreateMetricCard(summaryGrid, 1, "TỔNG LƯƠNG RÒNG", Money(teacher.EarnedAmount), "#2563EB");
        var settledValueText = CreateMetricCard(summaryGrid, 2, "ĐÃ TRẢ / CẤN TRƯỚC", Money(teacher.SettledAmount), "#10B981");
        var dueValueText = CreateMetricCard(summaryGrid, 3, "CÒN PHẢI CHUYỂN", Money(teacher.UnpaidEarned), "#EF4444");
        root.Children.Add(summaryGrid);

        // Input Form (2 columns)
        var formGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bonusBox = CreateMoneyTextBox(teacher.BonusAmount);
        var deductionBox = CreateMoneyTextBox(teacher.DeductionAmount);
        var cashAmountBox = CreateMoneyTextBox(teacher.UnpaidEarned);
        var applyAdvanceBox = CreateMoneyTextBox(0m);
        applyAdvanceBox.IsEnabled = teacher.RemainingAdvance > 0;

        var datePicker = new DatePicker
        {
            SelectedDate = DateTime.Today,
            Height = 34,
            Margin = new Thickness(0, 0, 0, 8),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var methodCombo = new ComboBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 8),
            DisplayMemberPath = nameof(PromptOption.Label),
            SelectedValuePath = nameof(PromptOption.Value),
            ItemsSource = new[]
            {
                new PromptOption("BankTransfer", "Chuyển khoản ngân hàng"),
                new PromptOption("Cash", "Tiền mặt"),
                new PromptOption("AdvanceOffset", "Chỉ cấn trừ tạm ứng")
            },
            SelectedValue = teacher.UnpaidEarned == 0 && teacher.RemainingAdvance > 0 ? "AdvanceOffset" : "BankTransfer"
        };
        var transferRefBox = CreatePlainTextBox(string.Empty, "VD: FT26334..., UNC-01");
        var periodLabelBox = CreatePlainTextBox($"T{fromMonth:MM/yyyy}", "VD: T11/2026");
        var notesBox = new TextBox
        {
            Text = $"Thanh toán lương T{fromMonth:MM/yyyy} - {teacher.TeacherName}",
            Height = 56,
            Padding = new Thickness(8, 5, 8, 5),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Style = Application.Current.TryFindResource("ModernTextBox") as Style,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var notesEditedManually = false;
        var updatingNotesProgrammatically = false;
        notesBox.TextChanged += (_, _) =>
        {
            if (!updatingNotesProgrammatically)
                notesEditedManually = true;
        };

        ClassScopePickerState? scopeState = null;
        Action? refreshPreviewRef = null;
        var (scopeCard, builtScopeState) = BuildClassScopePicker(sessions, preselectedClassLmsIds, autoFillCash =>
        {
            if (scopeState is null) return;
            var selected = scopeState.GetSelectedClasses();
            if (autoFillCash)
            {
                var targetCash = scopeState.IsClassSpecificMode
                    ? Math.Min(teacher.UnpaidEarned, selected.Sum(x => x.UnpaidAmount))
                    : teacher.UnpaidEarned;
                applyAdvanceBox.Text = "0";
                cashAmountBox.Text = string.Format(Vi, "{0:N0}", Math.Round(targetCash, 0, MidpointRounding.AwayFromZero));
            }
            if (!notesEditedManually)
            {
                updatingNotesProgrammatically = true;
                notesBox.Text = BuildDefaultPayoutNotes(teacher.TeacherName, fromMonth, selected);
                updatingNotesProgrammatically = false;
            }
            refreshPreviewRef?.Invoke();
        });
        scopeState = builtScopeState;
        if (scopeCard is not null)
        {
            root.Children.Add(scopeCard);
            if (scopeState.IsClassSpecificMode)
            {
                var preSelected = scopeState.GetSelectedClasses();
                var initialScopedCash = Math.Min(teacher.UnpaidEarned, preSelected.Sum(x => x.UnpaidAmount));
                cashAmountBox.Text = string.Format(Vi, "{0:N0}", Math.Round(initialScopedCash, 0, MidpointRounding.AwayFromZero));
                updatingNotesProgrammatically = true;
                notesBox.Text = BuildDefaultPayoutNotes(teacher.TeacherName, fromMonth, preSelected);
                updatingNotesProgrammatically = false;
            }
        }

        // Row 0: Bonus & Deduction
        AddFormField(formGrid, 0, 0, "Tiền thưởng / phụ cấp (VNĐ · 000.000)", bonusBox);
        AddFormField(formGrid, 0, 2, "Tiền khấu trừ / phạt (VNĐ · 000.000)", deductionBox);

        // Row 1: Cash Transfer & Advance Offset
        AddFormField(formGrid, 1, 0, "Tiền mặt chuyển đợt này (VNĐ · 000.000) *", cashAmountBox);
        AddFormField(formGrid, 1, 2, $"Cấn trừ thêm từ ứng dư (tối đa {Money(teacher.RemainingAdvance)})", applyAdvanceBox);

        // Row 2: Payment Method & Date
        AddFormField(formGrid, 2, 0, "Phương thức thanh toán *", methodCombo);
        AddFormField(formGrid, 2, 2, "Ngày chuyển lương *", datePicker);

        // Row 3: Transfer Reference & Period
        AddFormField(formGrid, 3, 0, "Mã giao dịch / số UNC ngân hàng", transferRefBox);
        AddFormField(formGrid, 3, 2, "Kỳ quyết toán", periodLabelBox);

        root.Children.Add(formGrid);

        // Quick preset buttons (Full 100%, Partial 50%, Advance only)
        var quickRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var payFullBtn = CreateQuickButton("Trả đủ 100% (sạch nợ)");
        var payHalfBtn = CreateQuickButton("Trả trước 50% (1 phần)");
        var payQuarterBtn = CreateQuickButton("Trả trước 30% (1 phần)");
        var clearAmountBtn = CreateQuickButton("Chỉ cấn ứng (0 đ tiền mặt)");
        clearAmountBtn.Visibility = teacher.RemainingAdvance > 0 ? Visibility.Visible : Visibility.Collapsed;
        quickRow.Children.Add(payFullBtn);
        quickRow.Children.Add(payHalfBtn);
        quickRow.Children.Add(payQuarterBtn);
        quickRow.Children.Add(clearAmountBtn);
        root.Children.Add(quickRow);

        // Live After-Payout Status Banner
        var statusBanner = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(1)
        };
        var statusBannerText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        statusBanner.Child = statusBannerText;
        root.Children.Add(statusBanner);

        // Notes
        root.Children.Add(new TextBlock
        {
            Text = "Nội dung chuyển khoản / ghi chú quyết toán",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#475569"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        root.Children.Add(notesBox);

        // Live SePay VietQR Card (visible for BankTransfer)
        var qrController = BuildSePayVietQrPanel(
            dialog,
            teacher,
            apiClient,
            getCashAmount: () => PromptDialog.TryParseVnd(cashAmountBox.Text, 0, decimal.MaxValue, out var v) ? v : 0m,
            getRawNotes: () => notesBox.Text ?? string.Empty,
            transferRefBox: transferRefBox,
            datePicker: datePicker,
            onBankInfoSynced: UpdateHeaderBankSummary);
        qrController.SetVisible(string.Equals(methodCombo.SelectedValue as string, "BankTransfer", StringComparison.OrdinalIgnoreCase));
        root.Children.Add(qrController.Container);

        methodCombo.SelectionChanged += (_, _) =>
        {
            qrController.SetVisible(string.Equals(methodCombo.SelectedValue as string, "BankTransfer", StringComparison.OrdinalIgnoreCase));
        };
        notesBox.TextChanged += (_, _) => qrController.RefreshQr();

        // Cloudinary Bill/Proof Upload Section
        var proofCard = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var proofGrid = new Grid();
        proofGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        proofGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var proofLeft = new StackPanel();
        proofLeft.Children.Add(new TextBlock
        {
            Text = "Ảnh bill / Ủy nhiệm chi đã chuyển khoản (lưu Cloudinary)",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B")
        });
        var proofFileLabel = new TextBlock
        {
            Text = "Chưa chọn ảnh chứng từ (hỗ trợ JPG, PNG, WEBP, PDF ≤ 15MB — có thể bổ sung sau ở tab Lịch sử).",
            FontSize = 11,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 6)
        };
        proofLeft.Children.Add(proofFileLabel);
        var proofBtnRow = new WrapPanel();
        var pickProofBtn = new Button
        {
            Content = "Chọn ảnh / PDF bill CK...",
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        var clearProofBtn = new Button
        {
            Content = "Bỏ chọn",
            Height = 30,
            Padding = new Thickness(10, 0, 10, 0),
            Visibility = Visibility.Collapsed,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        proofBtnRow.Children.Add(pickProofBtn);
        proofBtnRow.Children.Add(clearProofBtn);
        proofLeft.Children.Add(proofBtnRow);
        Grid.SetColumn(proofLeft, 0);
        proofGrid.Children.Add(proofLeft);

        var proofPreviewBorder = new Border
        {
            Width = 86,
            Height = 86,
            CornerRadius = new CornerRadius(8),
            BorderBrush = ThemeService.GetBrush("BorderMediumBrush", "#CBD5E1"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(10, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            ClipToBounds = true
        };
        var proofThumbnail = new Image { Stretch = Stretch.UniformToFill };
        proofPreviewBorder.Child = proofThumbnail;
        Grid.SetColumn(proofPreviewBorder, 1);
        proofGrid.Children.Add(proofPreviewBorder);

        proofCard.Child = proofGrid;
        root.Children.Add(proofCard);

        pickProofBtn.Click += (_, _) =>
        {
            var picker = new OpenFileDialog
            {
                Title = "Chọn ảnh bill / chứng từ chuyển khoản",
                Filter = "Ảnh & PDF chứng từ (*.jpg;*.jpeg;*.png;*.webp;*.gif;*.pdf)|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.pdf"
            };
            if (picker.ShowDialog(dialog) != true) return;
            var info = new FileInfo(picker.FileName);
            if (info.Length > 15 * 1024 * 1024)
            {
                MessageBox.Show(dialog, "Tệp chứng từ vượt quá giới hạn 15 MB.", "Tệp quá lớn", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            selectedProofPath = picker.FileName;
            proofFileLabel.Text = $"Đã chọn: {info.Name} ({info.Length / 1024.0:N0} KB)";
            clearProofBtn.Visibility = Visibility.Visible;
            if (ImageExtensions.Contains(info.Extension, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(picker.FileName);
                    bitmap.DecodePixelWidth = 180;
                    bitmap.EndInit();
                    proofThumbnail.Source = bitmap;
                    proofPreviewBorder.Visibility = Visibility.Visible;
                }
                catch
                {
                    proofPreviewBorder.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                proofPreviewBorder.Visibility = Visibility.Collapsed;
            }
        };

        clearProofBtn.Click += (_, _) =>
        {
            selectedProofPath = null;
            proofFileLabel.Text = "Chưa chọn ảnh chứng từ (hỗ trợ JPG, PNG, WEBP, PDF ≤ 15MB — có thể bổ sung sau ở tab Lịch sử).";
            proofThumbnail.Source = null;
            proofPreviewBorder.Visibility = Visibility.Collapsed;
            clearProofBtn.Visibility = Visibility.Collapsed;
        };

        var autoPayslipCheck = new CheckBox
        {
            Content = "Mở ngay Phiếu xác nhận chuyển lương (A4) sau khi lưu thành công",
            IsChecked = true,
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B")
        };
        root.Children.Add(autoPayslipCheck);

        // Helper for live recalculation
        decimal ReadNonNegative(TextBox box) =>
            PromptDialog.TryParseVnd(box.Text, 0, decimal.MaxValue, out var v) ? v : 0m;

        (decimal Bonus, decimal Deduction, decimal NetEarned, decimal GlobalMaxDue, decimal ScopeMaxDue, decimal Cash, decimal Advance, decimal GlobalRemainingAfter, decimal ScopeRemainingAfter, List<TeacherClassPayoutOption> SelectedClasses) ComputeState()
        {
            var bonus = ReadNonNegative(bonusBox);
            var deduction = ReadNonNegative(deductionBox);
            var netEarned = Math.Max(0m, teacher.GrossEarnedAmount + bonus - deduction);
            var settledBefore = Math.Min(netEarned, teacher.SettledAmount);
            var globalMaxDue = Math.Max(0m, netEarned - settledBefore);
            var selectedClasses = scopeState?.GetSelectedClasses() ?? [];
            var scopeMaxDue = scopeState?.IsClassSpecificMode == true
                ? Math.Min(globalMaxDue, selectedClasses.Sum(x => x.UnpaidAmount) + Math.Max(0m, bonus - deduction))
                : globalMaxDue;
            var cash = ReadNonNegative(cashAmountBox);
            var adv = teacher.RemainingAdvance > 0 ? ReadNonNegative(applyAdvanceBox) : 0m;
            var globalRemAfter = Math.Max(0m, globalMaxDue - cash - adv);
            var scopeRemAfter = Math.Max(0m, scopeMaxDue - cash - adv);
            return (bonus, deduction, netEarned, globalMaxDue, scopeMaxDue, cash, adv, globalRemAfter, scopeRemAfter, selectedClasses);
        }

        void RefreshLivePreview()
        {
            var s = ComputeState();
            var isScoped = scopeState?.IsClassSpecificMode == true;
            grossValueText.Text = Money(isScoped ? s.SelectedClasses.Sum(x => x.EarnedAmount) : teacher.GrossEarnedAmount);
            netValueText.Text = Money(s.NetEarned);
            settledValueText.Text = Money(isScoped ? s.SelectedClasses.Sum(x => x.SettledAmount) : Math.Min(s.NetEarned, teacher.SettledAmount));
            dueValueText.Text = Money(s.ScopeMaxDue);

            if (isScoped && s.SelectedClasses.Count == 0)
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(24, 245, 158, 11));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                statusBannerText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
                statusBannerText.Text = "⚠ Bạn đang ở chế độ thanh toán theo khóa/lớp nhưng chưa tích chọn khóa/lớp nào.";
            }
            else if (s.Cash + s.Advance > s.ScopeMaxDue)
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(26, 239, 68, 68));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                statusBannerText.Foreground = new SolidColorBrush(Color.FromRgb(220, 38, 38));
                statusBannerText.Text = isScoped
                    ? $"⚠ Tổng chuyển + cấn ứng ({Money(s.Cash + s.Advance)}) vượt công nợ của {s.SelectedClasses.Count} khóa/lớp đã chọn ({Money(s.ScopeMaxDue)})."
                    : $"⚠ Tổng chuyển + cấn ứng ({Money(s.Cash + s.Advance)}) vượt mức còn phải trả ({Money(s.ScopeMaxDue)}). Vui lòng điều chỉnh lại.";
            }
            else if (s.Cash + s.Advance <= 0)
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(24, 245, 158, 11));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                statusBannerText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
                statusBannerText.Text = "Nhập số tiền chuyển hoặc phần cấn trừ tạm ứng lớn hơn 0 đ.";
            }
            else if (s.ScopeRemainingAfter == 0m)
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(26, 16, 185, 129));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                statusBannerText.Foreground = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                statusBannerText.Text = isScoped && s.GlobalRemainingAfter > 0m
                    ? $"✓ TRẢ ĐỦ 100% CHO {s.SelectedClasses.Count} KHÓA/LỚP ĐÃ CHỌN ({Money(s.Cash + s.Advance)} · {VietnameseNumberToWords.ToVndWords(s.Cash)}) — Các khóa/lớp khác chưa chọn còn lại {Money(s.GlobalRemainingAfter)}."
                    : $"✓ TRẢ ĐỦ 100% ({Money(s.Cash + s.Advance)} · bằng chữ: {VietnameseNumberToWords.ToVndWords(s.Cash)}) — Sau khi lưu sẽ SẠCH CÔNG NỢ và đồng bộ CSCA Course sang 'Đã thanh toán xong'.";
            }
            else
            {
                statusBanner.Background = new SolidColorBrush(Color.FromArgb(24, 99, 102, 241));
                statusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(99, 102, 241));
                statusBannerText.Foreground = new SolidColorBrush(Color.FromRgb(79, 70, 229));
                statusBannerText.Text = isScoped
                    ? $"◐ THANH TOÁN 1 PHẦN CHO {s.SelectedClasses.Count} KHÓA/LỚP ĐÃ CHỌN ({Money(s.Cash + s.Advance)}) — Phạm vi chọn còn {Money(s.ScopeRemainingAfter)} (tổng nợ toàn bộ GV còn {Money(s.GlobalRemainingAfter)})."
                    : $"◐ THANH TOÁN MỘT PHẦN ({Money(s.Cash + s.Advance)}) — Còn nợ lại {Money(s.GlobalRemainingAfter)}. Hệ thống vẫn đồng bộ CSCA Course trạng thái 'Trả 1 phần (còn nợ)' để theo dõi tiếp.";
            }
        }
        refreshPreviewRef = RefreshLivePreview;

        bonusBox.TextChanged += (_, _) => RefreshLivePreview();
        deductionBox.TextChanged += (_, _) => RefreshLivePreview();
        cashAmountBox.TextChanged += (_, _) =>
        {
            RefreshLivePreview();
            qrController.RefreshQr();
        };
        applyAdvanceBox.TextChanged += (_, _) => RefreshLivePreview();

        payFullBtn.Click += (_, _) =>
        {
            var s = ComputeState();
            applyAdvanceBox.Text = "0";
            cashAmountBox.Text = string.Format(Vi, "{0:N0}", s.ScopeMaxDue);
        };
        payHalfBtn.Click += (_, _) =>
        {
            var s = ComputeState();
            applyAdvanceBox.Text = "0";
            cashAmountBox.Text = string.Format(Vi, "{0:N0}", Math.Round(s.ScopeMaxDue * 0.5m / 1000m, 0) * 1000m);
        };
        payQuarterBtn.Click += (_, _) =>
        {
            var s = ComputeState();
            applyAdvanceBox.Text = "0";
            cashAmountBox.Text = string.Format(Vi, "{0:N0}", Math.Round(s.ScopeMaxDue * 0.3m / 1000m, 0) * 1000m);
        };
        clearAmountBtn.Click += (_, _) =>
        {
            var s = ComputeState();
            cashAmountBox.Text = "0";
            applyAdvanceBox.Text = string.Format(Vi, "{0:N0}", Math.Min(teacher.RemainingAdvance, s.ScopeMaxDue));
            methodCombo.SelectedValue = "AdvanceOffset";
        };

        RefreshLivePreview();

        // Action Buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancelBtn = new Button
        {
            Content = "Hủy",
            Width = 96,
            Height = 36,
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        var confirmBtn = new Button
        {
            Content = "Xác nhận chuyển lương & Đồng bộ",
            Height = 36,
            Padding = new Thickness(16, 0, 16, 0),
            IsDefault = true,
            Style = Application.Current.TryFindResource("PrimaryGradientButton") as Style
        };
        confirmBtn.Click += (_, _) =>
        {
            var s = ComputeState();
            var isScoped = scopeState?.IsClassSpecificMode == true;
            if (isScoped && s.SelectedClasses.Count == 0)
            {
                MessageBox.Show(dialog, "Vui lòng tích chọn ít nhất 1 khóa/lớp cần thanh toán, hoặc chuyển sang chế độ 'Toàn bộ công nợ giáo viên'.", "Chưa chọn khóa/lớp", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (s.Cash + s.Advance <= 0)
            {
                MessageBox.Show(dialog, "Tổng tiền mặt chuyển và phần cấn trừ ứng phải lớn hơn 0 đ.", "Chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (s.Advance > teacher.RemainingAdvance)
            {
                MessageBox.Show(dialog, $"Phần cấn trừ ứng không được vượt số ứng còn dư ({Money(teacher.RemainingAdvance)}).", "Chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (s.Cash + s.Advance > s.ScopeMaxDue)
            {
                MessageBox.Show(dialog, $"Tổng tiền thanh toán + cấn ứng ({Money(s.Cash + s.Advance)}) vượt số còn phải trả của phạm vi đang chọn ({Money(s.ScopeMaxDue)}).", "Chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!datePicker.SelectedDate.HasValue || datePicker.SelectedDate.Value.Date > DateTime.Today)
            {
                MessageBox.Show(dialog, "Ngày chuyển lương không hợp lệ hoặc nằm trong tương lai.", "Chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var scopeLine = isScoped
                ? $"• Khóa/lớp thanh toán ({s.SelectedClasses.Count}): {string.Join(", ", s.SelectedClasses.Select(c => c.ClassTitle))}\n"
                : "• Phạm vi: Toàn bộ công nợ giáo viên\n";
            var modeText = s.ScopeRemainingAfter == 0m
                ? (isScoped && s.GlobalRemainingAfter > 0m
                    ? $"TRẢ ĐỦ {s.SelectedClasses.Count} KHÓA/LỚP ĐÃ CHỌN (các lớp khác còn {Money(s.GlobalRemainingAfter)})"
                    : "TRẢ ĐỦ (SẠCH CÔNG NỢ)")
                : $"TRẢ MỘT PHẦN (phạm vi chọn còn {Money(s.ScopeRemainingAfter)} · tổng nợ còn {Money(s.GlobalRemainingAfter)})";
            var proofLine = selectedProofPath is not null
                ? $"Ảnh bill đính kèm: {Path.GetFileName(selectedProofPath)} (tải lên Cloudinary)"
                : "Ảnh bill đính kèm: Chưa chọn (có thể bổ sung sau ở tab Lịch sử)";
            var confirmMsg =
                $"Xác nhận ghi nhận chuyển lương cho {teacher.TeacherName}?\n\n" +
                scopeLine +
                $"• Hình thức: {modeText}\n" +
                $"• Tiền mặt chuyển đợt này: {Money(s.Cash)} ({VietnameseNumberToWords.ToVndWords(s.Cash)})\n" +
                $"• Cấn trừ thêm tạm ứng: {Money(s.Advance)}\n" +
                $"• Thưởng / Khấu trừ kỳ này: +{Money(s.Bonus)} / -{Money(s.Deduction)}\n" +
                $"• {proofLine}\n\n" +
                $"Hệ thống sẽ hạch toán sổ quỹ và tự động đồng bộ sang Website CSCA Course.";

            if (MessageBox.Show(dialog, confirmMsg, "Xác nhận giao dịch tiền", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            submitted = new TeacherPayoutDraft(
                CashAmount: s.Cash,
                ApplyAdvanceAmount: s.Advance,
                BonusAmount: s.Bonus,
                DeductionAmount: s.Deduction,
                PaidDate: datePicker.SelectedDate.Value.Date,
                PaymentMethod: (methodCombo.SelectedValue as string) ?? "BankTransfer",
                TransferReference: string.IsNullOrWhiteSpace(transferRefBox.Text) ? null : transferRefBox.Text.Trim(),
                PeriodLabel: string.IsNullOrWhiteSpace(periodLabelBox.Text) ? $"T{fromMonth:MM/yyyy}" : periodLabelBox.Text.Trim(),
                Notes: notesBox.Text.Trim(),
                ProofFilePath: selectedProofPath,
                OpenPayslipAfterSave: autoPayslipCheck.IsChecked == true,
                TargetClassLmsIds: scopeState?.TargetClassIds);
            dialog.DialogResult = true;
        };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(confirmBtn);
        root.Children.Add(buttons);

        dialog.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root
        };

        if (dialog.ShowDialog() == true && submitted is not null)
        {
            draft = submitted;
            return true;
        }
        return false;
    }

    public static void ShowProofViewer(Window? owner, ApiClient.FinanceTeacherPayoutHistoryItem payout)
    {
        if (string.IsNullOrWhiteSpace(payout.ProofUrl))
            return;

        var isPdf = payout.ProofUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(payout.ProofFileName) && payout.ProofFileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (isPdf)
        {
            Process.Start(new ProcessStartInfo(payout.ProofUrl) { UseShellExecute = true });
            return;
        }

        var viewer = new Window
        {
            Title = $"Ảnh bill chuyển khoản · {payout.ReceiptCode} · {payout.TeacherName}",
            Width = 760,
            Height = 680,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            Background = ThemeService.GetBrush("CardBgBrush", "#FFFFFF"),
            Foreground = ThemeService.GetBrush("TextDarkBrush", "#1E293B")
        };

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new TextBlock
        {
            Text = $"{payout.ReceiptCode} · {payout.TeacherName} · Thực chuyển: {Money(payout.CashAmount)} · Ngày {payout.PaidAtDisplay}",
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var imgBorder = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8)
        };
        try
        {
            var img = new Image
            {
                Source = new BitmapImage(new Uri(payout.ProofUrl)),
                Stretch = Stretch.Uniform
            };
            imgBorder.Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = img
            };
        }
        catch
        {
            imgBorder.Child = new TextBlock
            {
                Text = "Không tải trực tiếp được ảnh xem trước. Nhấn 'Mở trên trình duyệt' để xem tệp chứng từ.",
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
        Grid.SetRow(imgBorder, 1);
        grid.Children.Add(imgBorder);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var openBrowserBtn = new Button
        {
            Content = "Mở ảnh gốc trên trình duyệt",
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        openBrowserBtn.Click += (_, _) => Process.Start(new ProcessStartInfo(payout.ProofUrl) { UseShellExecute = true });
        var closeBtn = new Button
        {
            Content = "Đóng",
            Width = 90,
            Height = 34,
            IsCancel = true,
            Style = Application.Current.TryFindResource("PrimaryGradientButton") as Style
        };
        footer.Children.Add(openBrowserBtn);
        footer.Children.Add(closeBtn);
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        viewer.Content = grid;
        viewer.ShowDialog();
    }

    private static TextBlock CreateMetricCard(Grid parent, int col, string label, string value, string accentHex)
    {
        var border = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("BorderLightBrush", "#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(col == 0 ? 0 : 4, 0, col == 3 ? 0 : 4, 0)
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B")
        });
        var val = new TextBlock
        {
            Text = value,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(accentHex)!,
            Margin = new Thickness(0, 2, 0, 0)
        };
        stack.Children.Add(val);
        border.Child = stack;
        Grid.SetColumn(border, col);
        parent.Children.Add(border);
        return val;
    }

    private static TextBox CreateMoneyTextBox(decimal initialValue)
    {
        var box = new TextBox
        {
            Text = string.Format(Vi, "{0:N0}", Math.Round(initialValue, 0, MidpointRounding.AwayFromZero)),
            Height = 34,
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 8),
            TextAlignment = TextAlignment.Right,
            FontWeight = FontWeights.SemiBold,
            Style = Application.Current.TryFindResource("ModernTextBox") as Style
        };
        PromptDialog.AttachCurrencyFormatting(box);
        return box;
    }

    private static TextBox CreatePlainTextBox(string initial, string tooltip) => new()
    {
        Text = initial,
        Height = 34,
        Padding = new Thickness(8, 5, 8, 5),
        Margin = new Thickness(0, 0, 0, 8),
        ToolTip = tooltip,
        Style = Application.Current.TryFindResource("ModernTextBox") as Style
    };

    private static Button CreateQuickButton(string label) => new()
    {
        Content = label,
        Height = 28,
        Padding = new Thickness(10, 0, 10, 0),
        Margin = new Thickness(0, 0, 6, 4),
        FontSize = 11,
        Style = Application.Current.TryFindResource("OutlineButton") as Style
    };

    private static void AddFormField(Grid grid, int row, int col, string label, UIElement control)
    {
        while (grid.RowDefinitions.Count <= row)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#475569"),
            Margin = new Thickness(0, 0, 0, 3)
        });
        panel.Children.Add(control);
        Grid.SetRow(panel, row);
        Grid.SetColumn(panel, col);
        grid.Children.Add(panel);
    }

    private static string Money(decimal value) => string.Format(Vi, "{0:N0} đ", value);
}
