using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InternalManagement.Desktop.Services;

public static class SaasPaymentQrDialog
{
    public static bool Show(
        Window owner,
        ApiClient apiClient,
        ApiClient.TenantInvoiceItem invoice,
        ApiClient.SePayBillingConfigItem sePayConfig)
    {
        var submittedOrChanged = false;
        var dialog = new Window
        {
            Owner = owner,
            Title = $"Thanh toán gói {invoice.TargetPlanName} · {invoice.InvoiceNumber}",
            Width = 660,
            MinWidth = 560,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new StackPanel();

        // SePay mode banner
        var modeBanner = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        modeBanner.SetResourceReference(Border.BackgroundProperty, "SurfaceInfoBgBrush");
        modeBanner.SetResourceReference(Border.BorderBrushProperty, "SurfaceInfoBorderBrush");
        var modeText = new TextBlock
        {
            Text = sePayConfig.ModeDescription,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        };
        modeText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceInfoTextBrush");
        modeBanner.Child = modeText;
        root.Children.Add(modeBanner);

        // Two-column QR + Bank details
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // QR Card
        var qrCard = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10),
            VerticalAlignment = VerticalAlignment.Top
        };
        var qrStack = new StackPanel();
        var qrImage = new Image
        {
            Width = 216,
            Height = 216,
            Stretch = Stretch.Uniform
        };
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(invoice.VietQrUrl, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            qrImage.Source = bmp;
        }
        catch
        {
            // Offline fallback: bank details remain copyable on the right
        }
        qrStack.Children.Add(qrImage);
        qrStack.Children.Add(new TextBlock
        {
            Text = "Quét mã VietQR bằng app Ngân hàng",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        });
        qrCard.Child = qrStack;
        Grid.SetColumn(qrCard, 0);
        grid.Children.Add(qrCard);

        // Bank Details Card
        var detailsCard = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12)
        };
        detailsCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
        detailsCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var details = new StackPanel();
        AddInfoRow(details, "Gói dịch vụ", $"{invoice.TargetPlanName} ({invoice.CycleLabel})");
        AddInfoRow(details, "Số tiền cần chuyển", invoice.AmountDisplay, highlight: true);
        AddInfoRow(details, "Ngân hàng", sePayConfig.BankCode);
        AddInfoRow(details, "Số tài khoản", sePayConfig.AccountNumber);
        AddInfoRow(details, "Chủ tài khoản", sePayConfig.AccountName);
        AddInfoRow(details, "Nội dung chuyển khoản *", invoice.PaymentReference, highlight: true);

        var copyBtn = new Button
        {
            Content = "Sao chép nội dung CK",
            Height = 32,
            Margin = new Thickness(0, 6, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 0, 12, 0)
        };
        if (Application.Current.TryFindResource("OutlineButton") is Style outlineStyle) copyBtn.Style = outlineStyle;
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(invoice.PaymentReference);
                copyBtn.Content = "✓ Đã sao chép nội dung";
            }
            catch { }
        };
        details.Children.Add(copyBtn);

        var noteLbl = new TextBlock
        {
            Text = "Ghi chú / Mã giao dịch ngân hàng (tùy chọn khi báo đã CK)",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 4)
        };
        noteLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        details.Children.Add(noteLbl);

        var noteBox = new TextBox
        {
            Height = 32,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        if (Application.Current.TryFindResource("ModernTextBox") is Style tbStyle) noteBox.Style = tbStyle;
        details.Children.Add(noteBox);

        detailsCard.Child = details;
        Grid.SetColumn(detailsCard, 2);
        grid.Children.Add(detailsCard);
        root.Children.Add(grid);

        var statusText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "SurfaceSuccessTextBrush");
        root.Children.Add(statusText);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var submitProofBtn = new Button
        {
            Content = "Tôi đã chuyển khoản (Gửi đối soát)",
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var closeBtn = new Button
        {
            Content = "Đóng",
            Width = 90,
            Height = 34,
            IsCancel = true
        };
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style primaryStyle) submitProofBtn.Style = primaryStyle;
        if (Application.Current.TryFindResource("OutlineButton") is Style closeStyle) closeBtn.Style = closeStyle;

        submitProofBtn.Click += async (_, _) =>
        {
            submitProofBtn.IsEnabled = false;
            var updated = await apiClient.SubmitBillingTransferProofAsync(invoice.Id, noteBox.Text);
            if (updated is not null)
            {
                submittedOrChanged = true;
                statusText.Text = "✓ Đã ghi nhận xác nhận chuyển khoản! Nếu SePay Auto Webhook đang hoạt động gói sẽ tự kích hoạt trong vài giây, hoặc Admin sẽ duyệt 1-click.";
                statusText.Visibility = Visibility.Visible;
                submitProofBtn.Content = "✓ Đã gửi xác nhận";
            }
            else
            {
                submitProofBtn.IsEnabled = true;
                MessageBox.Show(apiClient.LastManagementOperationError ?? "Không thể gửi xác nhận.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        buttons.Children.Add(submitProofBtn);
        buttons.Children.Add(closeBtn);

        DialogChrome.BuildModalShell(
            dialog,
            $"Thanh toán VietQR · {invoice.InvoiceNumber}",
            "Quét QR SePay hoặc chuyển khoản đúng nội dung để tự động kích hoạt gói",
            "\uE8C7",
            root,
            buttons);
        dialog.ShowDialog();
        return submittedOrChanged;
    }

    private static void AddInfoRow(Panel parent, string label, string value, bool highlight = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        DockPanel.SetDock(lbl, Dock.Left);
        row.Children.Add(lbl);

        var val = new TextBlock
        {
            Text = value,
            FontSize = highlight ? 12.5 : 11.5,
            FontWeight = highlight ? FontWeights.Bold : FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        val.SetResourceReference(TextBlock.ForegroundProperty, highlight ? "PrimaryBrush" : "TextDarkBrush");
        row.Children.Add(val);
        parent.Children.Add(row);
    }
}
