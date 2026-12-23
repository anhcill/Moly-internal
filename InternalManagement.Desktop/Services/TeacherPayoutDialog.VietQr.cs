using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace InternalManagement.Desktop.Services;

public static partial class TeacherPayoutDialog
{
    private static readonly HttpClient SePayQrHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private sealed class SePayQrPanelController : IDisposable
    {
        public Border Container { get; }
        public string TrackingCode { get; }
        public Action RefreshQr { get; }
        public Action<bool> SetVisible { get; }
        private readonly Action _dispose;

        public SePayQrPanelController(
            Border container,
            string trackingCode,
            Action refreshQr,
            Action<bool> setVisible,
            Action dispose)
        {
            Container = container;
            TrackingCode = trackingCode;
            RefreshQr = refreshQr;
            SetVisible = setVisible;
            _dispose = dispose;
        }

        public void Dispose() => _dispose();
    }

    private static SePayQrPanelController BuildSePayVietQrPanel(
        Window ownerDialog,
        ApiClient.FinanceTeacherCostItem teacher,
        ApiClient? apiClient,
        Func<decimal> getCashAmount,
        Func<string> getRawNotes,
        TextBox transferRefBox,
        DatePicker datePicker,
        Action<string?, string?, string?>? onBankInfoSynced = null)
    {
        var trackingCode = SePayVietQrHelper.GenerateTrackingCode();
        var savedBankCode = SePayVietQrHelper.ResolveBankCode(teacher.BankName);
        var savedAccount = SePayVietQrHelper.SanitizeAccountNumber(teacher.BankAccountNumber).ToUpperInvariant();
        var savedHolder = teacher.BankAccountHolder?.Trim() ?? string.Empty;
        var resolvedBankCode = savedBankCode;
        var initialAccount = savedAccount;

        var card = new Border
        {
            Background = ThemeService.GetBrush("CardAltBgBrush", "#F8FAFC"),
            BorderBrush = ThemeService.GetBrush("SurfaceInfoBorderBrush", "#93C5FD"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var outerGrid = new Grid();
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(182) });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: QR Box
        var qrFrame = new Border
        {
            Width = 176,
            Height = 176,
            Background = Brushes.White,
            BorderBrush = ThemeService.GetBrush("BorderMediumBrush", "#CBD5E1"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6),
            VerticalAlignment = VerticalAlignment.Center
        };
        var qrGrid = new Grid();
        var qrImage = new Image { Stretch = Stretch.Uniform };
        var qrPlaceholder = new TextBlock
        {
            Text = "Nhập Ngân hàng & STK\nđể tạo mã VietQR SePay",
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            Margin = new Thickness(8)
        };
        qrGrid.Children.Add(qrImage);
        qrGrid.Children.Add(qrPlaceholder);
        qrFrame.Child = qrGrid;
        Grid.SetColumn(qrFrame, 0);
        outerGrid.Children.Add(qrFrame);

        // Right: Bank selector + exact amount + exact memo + status
        var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var titleDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        titleDock.Children.Add(new TextBlock
        {
            Text = "CHUYỂN KHOẢN NHANH VIETQR (SEPAY)",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeService.GetBrush("PrimaryBrush", "#2563EB"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var codeBadge = new Border
        {
            Background = ThemeService.GetBrush("SurfaceInfoBgBrush", "#EFF6FF"),
            BorderBrush = ThemeService.GetBrush("SurfaceInfoBorderBrush", "#BFDBFE"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new TextBlock
            {
                Text = $"Mã đối soát: {trackingCode}",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeService.GetBrush("SurfaceInfoTextBrush", "#1D4ED8")
            }
        };
        DockPanel.SetDock(codeBadge, Dock.Right);
        titleDock.Children.Add(codeBadge);
        rightStack.Children.Add(titleDock);

        // Bank + Account quick inputs (pre-filled from teacher profile; editable if missing)
        var bankRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        bankRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        bankRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        bankRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bankCombo = new ComboBox
        {
            Height = 30,
            DisplayMemberPath = nameof(SePayBankOption.Label),
            SelectedValuePath = nameof(SePayBankOption.Code),
            ItemsSource = SePayVietQrHelper.SupportedBanks,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Chọn ngân hàng nhận lương của giáo viên"
        };
        if (!string.IsNullOrWhiteSpace(resolvedBankCode))
        {
            bankCombo.SelectedValue = resolvedBankCode;
        }
        Grid.SetColumn(bankCombo, 0);
        bankRow.Children.Add(bankCombo);

        var accountBox = CreatePlainTextBox(initialAccount, "Số tài khoản nhận lương...");
        accountBox.Height = 30;
        accountBox.Margin = new Thickness(0);
        Grid.SetColumn(accountBox, 2);
        bankRow.Children.Add(accountBox);
        rightStack.Children.Add(bankRow);

        // Live amount + holder line
        var amountRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var amountDisplay = new TextBlock
        {
            Text = "Số tiền: 0 đ",
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129)),
            VerticalAlignment = VerticalAlignment.Center
        };
        amountRow.Children.Add(amountDisplay);
        var holderText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(savedHolder) ? string.Empty : $"Chủ TK: {savedHolder}",
            FontSize = 11,
            Foreground = ThemeService.GetBrush("TextMutedBrush", "#64748B"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = string.IsNullOrWhiteSpace(savedHolder) ? Visibility.Collapsed : Visibility.Visible
        };
        DockPanel.SetDock(holderText, Dock.Right);
        amountRow.Children.Add(holderText);
        rightStack.Children.Add(amountRow);

        // Exact transfer memo embedded into QR
        var memoBox = new TextBox
        {
            IsReadOnly = true,
            Height = 30,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6),
            Style = Application.Current.TryFindResource("ModernTextBox") as Style,
            ToolTip = "Nội dung chuyển khoản tự động nhúng trong mã QR (không dấu, chuẩn ngân hàng)"
        };
        rightStack.Children.Add(memoBox);

        // Copy & Refresh actions
        var actionRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var copyAccBtn = CreateQuickButton("Sao chép STK");
        var copyAmtBtn = CreateQuickButton("Sao chép số tiền");
        var copyMemoBtn = CreateQuickButton("Sao chép nội dung");
        var reloadQrBtn = CreateQuickButton("↻ Tải lại QR");
        var checkSePayBtn = CreateQuickButton("✓ Kiểm tra SePay");
        var saveBankToProfileBtn = CreateQuickButton("💾 Lưu STK vào hồ sơ NV");
        saveBankToProfileBtn.ToolTip = "Lưu ngân hàng và số tài khoản này vào Hồ sơ nhân sự để tự động lấy cho các lần chuyển lương sau";
        saveBankToProfileBtn.Visibility = Visibility.Collapsed;
        checkSePayBtn.Visibility = apiClient is not null ? Visibility.Visible : Visibility.Collapsed;
        actionRow.Children.Add(copyAccBtn);
        actionRow.Children.Add(copyAmtBtn);
        actionRow.Children.Add(copyMemoBtn);
        actionRow.Children.Add(reloadQrBtn);
        actionRow.Children.Add(checkSePayBtn);
        actionRow.Children.Add(saveBankToProfileBtn);
        rightStack.Children.Add(actionRow);

        // Live SePay webhook confirmation status bar
        var sePayStatusBorder = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 5, 9, 5),
            Background = ThemeService.GetBrush("SurfaceInfoBgBrush", "#EFF6FF"),
            BorderBrush = ThemeService.GetBrush("SurfaceInfoBorderBrush", "#BFDBFE"),
            BorderThickness = new Thickness(1)
        };
        var sePayStatusText = new TextBlock
        {
            Text = "Quét mã QR bằng app ngân hàng → tiền và nội dung sẽ tự điền đúng 100%, sau đó bấm 'Xác nhận chuyển lương'.",
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("SurfaceInfoTextBrush", "#1E40AF")
        };
        sePayStatusBorder.Child = sePayStatusText;
        rightStack.Children.Add(sePayStatusBorder);

        Grid.SetColumn(rightStack, 2);
        outerGrid.Children.Add(rightStack);
        card.Child = outerGrid;

        // State & timers
        var disposed = false;
        var matchedBySePay = false;
        var userEditedBankFields = false;
        var suppressBankEvents = false;
        var lastQrUrl = string.Empty;
        CancellationTokenSource? qrFetchCts = null;

        void UpdateSaveBankButtonVisibility()
        {
            if (apiClient is null || teacher.EmployeeId == Guid.Empty)
            {
                saveBankToProfileBtn.Visibility = Visibility.Collapsed;
                return;
            }
            var currentCode = (bankCombo.SelectedValue as string) ?? string.Empty;
            var currentAcc = SePayVietQrHelper.SanitizeAccountNumber(accountBox.Text).ToUpperInvariant();
            var isValid = !string.IsNullOrWhiteSpace(currentCode) && currentAcc.Length is >= 6 and <= 34;
            var differsFromSaved = !string.Equals(currentCode, savedBankCode ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(currentAcc, savedAccount, StringComparison.OrdinalIgnoreCase);
            saveBankToProfileBtn.Visibility = isValid && differsFromSaved ? Visibility.Visible : Visibility.Collapsed;
        }

        var debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        var pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };

        void UpdateVisualFields(out string? qrUrl)
        {
            var amount = getCashAmount();
            var bankCode = (bankCombo.SelectedValue as string) ?? SePayVietQrHelper.ResolveBankCode(teacher.BankName);
            var account = SePayVietQrHelper.SanitizeAccountNumber(accountBox.Text);
            var memo = SePayVietQrHelper.BuildTransferContent(getRawNotes(), trackingCode);

            amountDisplay.Text = $"Số tiền QR: {Money(amount)}";
            memoBox.Text = memo;

            if (string.IsNullOrWhiteSpace(bankCode) || string.IsNullOrWhiteSpace(account))
            {
                qrUrl = null;
                qrImage.Source = null;
                qrPlaceholder.Text = string.IsNullOrWhiteSpace(bankCode)
                    ? "Chọn Ngân hàng & nhập STK\nđể hiện mã VietQR SePay"
                    : "Nhập số tài khoản giáo viên\nđể hiện mã VietQR SePay";
                qrPlaceholder.Visibility = Visibility.Visible;
                return;
            }

            if (amount <= 0m)
            {
                qrUrl = null;
                qrImage.Source = null;
                qrPlaceholder.Text = "Số tiền chuyển = 0 đ\n(chưa cần tạo mã QR)";
                qrPlaceholder.Visibility = Visibility.Visible;
                return;
            }

            qrUrl = SePayVietQrHelper.BuildQrImageUrl(bankCode, account, amount, memo);
        }

        async Task LoadQrImageAsync(string url, bool force = false)
        {
            if (disposed) return;
            if (!force && string.Equals(lastQrUrl, url, StringComparison.Ordinal) && qrImage.Source is not null)
                return;

            lastQrUrl = url;
            qrFetchCts?.Cancel();
            qrFetchCts?.Dispose();
            qrFetchCts = new CancellationTokenSource();
            var ct = qrFetchCts.Token;

            qrPlaceholder.Text = "Đang tải mã VietQR...";
            qrPlaceholder.Visibility = Visibility.Visible;

            try
            {
                var bytes = await SePayQrHttpClient.GetByteArrayAsync(url, ct);
                if (ct.IsCancellationRequested || disposed) return;

                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();

                if (!disposed)
                {
                    qrImage.Source = bmp;
                    qrPlaceholder.Visibility = Visibility.Collapsed;
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer input
            }
            catch
            {
                if (!disposed)
                {
                    qrImage.Source = null;
                    qrPlaceholder.Text = "Không tải được ảnh QR SePay.\nKiểm tra mạng hoặc bấm Tải lại QR.";
                    qrPlaceholder.Visibility = Visibility.Visible;
                }
            }
        }

        void ScheduleRefresh(bool immediate = false)
        {
            if (disposed) return;
            UpdateVisualFields(out var url);
            debounceTimer.Stop();
            if (url is null) return;

            if (immediate)
            {
                _ = LoadQrImageAsync(url, force: true);
            }
            else
            {
                debounceTimer.Start();
            }
        }

        debounceTimer.Tick += (_, _) =>
        {
            debounceTimer.Stop();
            if (disposed || card.Visibility != Visibility.Visible) return;
            UpdateVisualFields(out var url);
            if (url is not null)
                _ = LoadQrImageAsync(url);
        };

        async Task CheckSePayOnceAsync(bool manualTrigger)
        {
            if (disposed || matchedBySePay || apiClient is null || card.Visibility != Visibility.Visible)
                return;
            var amount = getCashAmount();
            if (amount <= 0m) return;

            try
            {
                var match = await apiClient.CheckSePayOutgoingMatchAsync(trackingCode, amount, refreshFromApi: manualTrigger);
                if (disposed || match is null) return;

                if (!match.WebhookConfigured)
                {
                    pollTimer.Stop();
                    if (manualTrigger)
                    {
                        sePayStatusText.Text = "ℹ Webhook SePay chưa gắn API Key trên Railway — bạn cứ quét QR chuyển rồi bấm 'Xác nhận chuyển lương' để lưu giao dịch.";
                    }
                    return;
                }

                if (match.Matched && match.Transaction is { } tx)
                {
                    matchedBySePay = true;
                    pollTimer.Stop();
                    if (!string.IsNullOrWhiteSpace(tx.ReferenceCode))
                        transferRefBox.Text = tx.ReferenceCode;
                    var localTxDate = tx.TransactionDateUtc.AddHours(7).Date;
                    if (localTxDate <= DateTime.Today)
                        datePicker.SelectedDate = localTxDate;

                    sePayStatusBorder.Background = new SolidColorBrush(Color.FromArgb(26, 16, 185, 129));
                    sePayStatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    sePayStatusText.Foreground = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                    sePayStatusText.Text = $"✓ SePay đã xác nhận chuyển thành công ({Money(tx.TransferAmount)} · {tx.Gateway} · Mã GD: {tx.ReferenceCode}) — Bấm 'Xác nhận chuyển lương' để lưu ngay!";
                }
                else
                {
                    sePayStatusText.Text = manualTrigger
                        ? $"● Chưa thấy biến động tiền ra khớp mã {trackingCode} ({Money(amount)}) — đợi vài giây sau khi chuyển hoặc bấm 'Xác nhận chuyển lương' để lưu ngay."
                        : $"● Đang lắng nghe SePay tự động khớp mã {trackingCode} — hoặc quét xong bấm 'Xác nhận chuyển lương' để lưu ngay.";
                }
            }
            catch
            {
                // Non-fatal background check
            }
        }

        pollTimer.Tick += async (_, _) => await CheckSePayOnceAsync(manualTrigger: false);
        checkSePayBtn.Click += async (_, _) => await CheckSePayOnceAsync(manualTrigger: true);

        bankCombo.SelectionChanged += (_, _) =>
        {
            if (!suppressBankEvents) userEditedBankFields = true;
            UpdateSaveBankButtonVisibility();
            ScheduleRefresh();
        };
        accountBox.TextChanged += (_, _) =>
        {
            if (!suppressBankEvents) userEditedBankFields = true;
            UpdateSaveBankButtonVisibility();
            ScheduleRefresh();
        };

        saveBankToProfileBtn.Click += async (_, _) =>
        {
            if (apiClient is null || teacher.EmployeeId == Guid.Empty) return;
            var chosenCode = (bankCombo.SelectedValue as string) ?? string.Empty;
            var cleanAcc = SePayVietQrHelper.SanitizeAccountNumber(accountBox.Text).ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(chosenCode) || cleanAcc.Length is < 6 or > 34)
            {
                sePayStatusText.Text = "⚠ Cần chọn ngân hàng và nhập STK hợp lệ (6–34 ký tự) trước khi lưu vào hồ sơ.";
                return;
            }

            saveBankToProfileBtn.IsEnabled = false;
            saveBankToProfileBtn.Content = "Đang lưu STK...";
            try
            {
                var emp = await apiClient.GetEmployeeAsync(teacher.EmployeeId);
                if (emp is null)
                {
                    sePayStatusText.Text = "⚠ Không tải được hồ sơ nhân sự để cập nhật STK (kiểm tra quyền Nhân sự).";
                    return;
                }

                var formattedBank = SePayVietQrHelper.FormatBankStorageName(chosenCode);
                var holderToSave = !string.IsNullOrWhiteSpace(savedHolder)
                    ? savedHolder
                    : SePayVietQrHelper.FormatAccountHolder(emp.FullName);
                var updateModel = new ApiClient.UpdateEmployeeModel(
                    emp.FullName, emp.Email, emp.Phone, emp.Position, emp.BaseSalary,
                    emp.DepartmentId, emp.BusinessUnitId, emp.JoinedDate, emp.Status,
                    emp.EmploymentType, emp.PartTimeCalculationMethod, emp.PartTimeUnitRate,
                    emp.CvUrlOrPath, emp.ProfessionalSummary, emp.Skills, emp.Experience,
                    emp.StatusChangedAt, emp.StatusReason,
                    BankName: formattedBank,
                    BankAccountNumber: cleanAcc,
                    BankAccountHolder: holderToSave);

                var updated = await apiClient.UpdateEmployeeAsync(emp.Id, updateModel);
                if (updated is null)
                {
                    sePayStatusText.Text = $"⚠ {apiClient.LastManagementOperationError ?? "Không lưu được STK về hồ sơ nhân sự."}";
                    return;
                }

                savedBankCode = chosenCode;
                savedAccount = cleanAcc;
                savedHolder = holderToSave;
                holderText.Text = $"Chủ TK: {holderToSave}";
                holderText.Visibility = Visibility.Visible;
                onBankInfoSynced?.Invoke(formattedBank, cleanAcc, holderToSave);
                UpdateSaveBankButtonVisibility();
                sePayStatusText.Text = $"✓ Đã lưu STK ({formattedBank} · {cleanAcc}) vào Hồ sơ nhân sự — các lần trả lương sau sẽ tự động điền sẵn!";
            }
            catch (Exception ex)
            {
                sePayStatusText.Text = $"⚠ Lỗi khi lưu STK vào hồ sơ nhân sự: {ex.Message}";
            }
            finally
            {
                saveBankToProfileBtn.IsEnabled = true;
                saveBankToProfileBtn.Content = "💾 Lưu STK vào hồ sơ NV";
            }
        };

        // Always pull latest saved bank account from Hồ sơ nhân sự when dialog opens
        if (apiClient is not null && teacher.EmployeeId != Guid.Empty)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var latestPayment = await apiClient.GetEmployeePaymentDetailsAsync(teacher.EmployeeId);
                    if (latestPayment is null || disposed) return;
                    var freshBankCode = SePayVietQrHelper.ResolveBankCode(latestPayment.BankName);
                    var freshAcc = SePayVietQrHelper.SanitizeAccountNumber(latestPayment.BankAccountNumber).ToUpperInvariant();
                    var freshHolder = latestPayment.BankAccountHolder?.Trim() ?? string.Empty;
                    var freshBankLabel = SePayVietQrHelper.FormatBankStorageName(latestPayment.BankName);

                    if (string.IsNullOrWhiteSpace(freshAcc) && string.IsNullOrWhiteSpace(freshBankCode))
                        return;

                    await ownerDialog.Dispatcher.InvokeAsync(() =>
                    {
                        if (disposed) return;
                        savedBankCode = freshBankCode;
                        savedAccount = freshAcc;
                        savedHolder = freshHolder;

                        if (!userEditedBankFields)
                        {
                            suppressBankEvents = true;
                            try
                            {
                                if (!string.IsNullOrWhiteSpace(freshBankCode))
                                    bankCombo.SelectedValue = freshBankCode;
                                if (!string.IsNullOrWhiteSpace(freshAcc))
                                    accountBox.Text = freshAcc;
                            }
                            finally
                            {
                                suppressBankEvents = false;
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(freshHolder))
                        {
                            holderText.Text = $"Chủ TK: {freshHolder}";
                            holderText.Visibility = Visibility.Visible;
                        }
                        onBankInfoSynced?.Invoke(freshBankLabel, freshAcc, freshHolder);
                        UpdateSaveBankButtonVisibility();
                        ScheduleRefresh(immediate: true);
                    });
                }
                catch
                {
                    // Non-fatal fallback to snapshot values
                }
            });
        }

        copyAccBtn.Click += (_, _) =>
        {
            var acc = SePayVietQrHelper.SanitizeAccountNumber(accountBox.Text);
            if (!string.IsNullOrWhiteSpace(acc))
                try { Clipboard.SetText(acc); } catch { }
        };
        copyAmtBtn.Click += (_, _) =>
        {
            var amt = (long)Math.Round(getCashAmount(), 0, MidpointRounding.AwayFromZero);
            if (amt > 0)
                try { Clipboard.SetText(amt.ToString(CultureInfo.InvariantCulture)); } catch { }
        };
        copyMemoBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(memoBox.Text))
                try { Clipboard.SetText(memoBox.Text); } catch { }
        };
        reloadQrBtn.Click += (_, _) => ScheduleRefresh(immediate: true);

        ownerDialog.Closed += (_, _) =>
        {
            disposed = true;
            debounceTimer.Stop();
            pollTimer.Stop();
            qrFetchCts?.Cancel();
            qrFetchCts?.Dispose();
        };

        // Pre-populate tracking code as default reference if user hasn't entered one
        if (string.IsNullOrWhiteSpace(transferRefBox.Text))
            transferRefBox.Text = trackingCode;

        ScheduleRefresh(immediate: true);
        if (apiClient is not null)
            pollTimer.Start();

        return new SePayQrPanelController(
            container: card,
            trackingCode: trackingCode,
            refreshQr: () => ScheduleRefresh(immediate: false),
            setVisible: visible =>
            {
                card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible)
                {
                    ScheduleRefresh(immediate: false);
                    if (apiClient is not null && !matchedBySePay && !pollTimer.IsEnabled)
                        pollTimer.Start();
                }
                else
                {
                    pollTimer.Stop();
                }
            },
            dispose: () =>
            {
                disposed = true;
                debounceTimer.Stop();
                pollTimer.Stop();
                qrFetchCts?.Cancel();
                qrFetchCts?.Dispose();
            });
    }
}
