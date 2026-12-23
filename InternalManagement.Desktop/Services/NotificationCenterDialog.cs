using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public static class NotificationCenterDialog
{
    public static string? Show(Window owner, ApiClient apiClient, Action<int>? onUnreadCountChanged = null)
    {
        string? navigateTarget = null;
        string? activeCategory = null;
        var unreadOnly = false;

        var dialog = new Window
        {
            Owner = owner,
            Title = "Trung tâm Thông báo & Nhắc việc",
            Width = 760,
            Height = 610,
            MinWidth = 660,
            MinHeight = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Row 0: Filter chips + Actions
        var toolbarGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var chipPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var filterButtons = new List<(Button Btn, string? Category, bool UnreadOnly)>();

        void AddFilterChip(string label, string? cat, bool onlyUnread)
        {
            var btn = new Button
            {
                Content = label,
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 4),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (Application.Current.TryFindResource("OutlineButton") is Style outline) btn.Style = outline;
            filterButtons.Add((btn, cat, onlyUnread));
            chipPanel.Children.Add(btn);
        }

        AddFilterChip("Tất cả", null, false);
        AddFilterChip("Chưa đọc", null, true);
        AddFilterChip("Bảo mật", "Security", false);
        AddFilterChip("Công nợ", "Debt", false);
        AddFilterChip("Tồn kho", "Inventory", false);
        AddFilterChip("Bảng lương", "Payroll", false);
        AddFilterChip("Đồng bộ", "DeadLetter", false);

        Grid.SetColumn(chipPanel, 0);
        toolbarGrid.Children.Add(chipPanel);

        var actionsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var scanBtn = new Button { Content = "⚡ Quét nhắc việc", Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 0), FontSize = 11.5 };
        var readAllBtn = new Button { Content = "✓ Đọc tất cả", Height = 30, Padding = new Thickness(12, 0, 12, 0), FontSize = 11.5 };
        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style primary) scanBtn.Style = primary;
        if (Application.Current.TryFindResource("OutlineButton") is Style outline2) readAllBtn.Style = outline2;
        actionsPanel.Children.Add(scanBtn);
        actionsPanel.Children.Add(readAllBtn);

        Grid.SetColumn(actionsPanel, 1);
        toolbarGrid.Children.Add(actionsPanel);
        Grid.SetRow(toolbarGrid, 0);
        root.Children.Add(toolbarGrid);

        // Row 1: Status bar
        var statusText = new TextBlock
        {
            Text = "Đang tải thông báo vận hành...",
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 10)
        };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Grid.SetRow(statusText, 1);
        root.Children.Add(statusText);

        // Row 2: Scrollable list
        var scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var listPanel = new StackPanel();
        scrollViewer.Content = listPanel;
        Grid.SetRow(scrollViewer, 2);
        root.Children.Add(scrollViewer);

        void UpdateChipHighlight()
        {
            foreach (var (btn, cat, onlyUnread) in filterButtons)
            {
                var isSelected = cat == activeCategory && onlyUnread == unreadOnly;
                if (Application.Current.TryFindResource(isSelected ? "PrimaryGradientButton" : "OutlineButton") is Style st)
                    btn.Style = st;
            }
        }

        async Task LoadFeedAsync()
        {
            UpdateChipHighlight();
            statusText.Text = "Đang tải thông báo...";
            listPanel.Children.Clear();

            var feed = await apiClient.GetNotificationsAsync(unreadOnly: unreadOnly, category: activeCategory, limit: 60);
            if (feed is null)
            {
                statusText.Text = apiClient.TakeLastApiError() ?? "Chưa thể tải thông báo từ máy chủ API.";
                return;
            }

            onUnreadCountChanged?.Invoke(feed.UnreadCount);
            statusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Hiển thị {0} thông báo · {1} chưa đọc (tự động quét mỗi ngày 08:00 giờ VN).",
                feed.Items.Count,
                feed.UnreadCount);

            if (feed.Items.Count == 0)
            {
                var emptyCard = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(24),
                    Margin = new Thickness(0, 12, 0, 0),
                    BorderThickness = new Thickness(1)
                };
                emptyCard.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
                emptyCard.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");
                var emptyText = new TextBlock
                {
                    Text = unreadOnly
                        ? "Tuyệt vời! Bạn không còn thông báo chưa đọc nào."
                        : "Chưa có cảnh báo vận hành nào trong mục này. Bấm \"Quét nhắc việc\" để kiểm tra công nợ, tồn kho, bảng lương và lỗi đồng bộ ngay.",
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                emptyCard.Child = emptyText;
                listPanel.Children.Add(emptyCard);
                return;
            }

            foreach (var item in feed.Items)
            {
                var accentHex = item.Severity switch
                {
                    "Critical" or "Danger" => "#EF4444",
                    "Warning" => "#F59E0B",
                    _ => "#3B82F6"
                };
                var accentBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));

                var card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 11, 14, 11),
                    Margin = new Thickness(0, 0, 0, 8),
                    BorderThickness = new Thickness(item.IsRead ? 1 : 1.5)
                };
                card.SetResourceReference(Border.BackgroundProperty, item.IsRead ? "CardAltBgBrush" : "CardBgBrush");
                card.SetResourceReference(Border.BorderBrushProperty, item.IsRead ? "BorderLightBrush" : "PrimaryBrush");

                var cardGrid = new Grid();
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var bar = new Border
                {
                    Background = accentBrush,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 2, 0, 2)
                };
                Grid.SetColumn(bar, 0);
                cardGrid.Children.Add(bar);

                var bodyStack = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };

                var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                var catPill = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = new SolidColorBrush(Color.FromArgb(35, accentBrush.Color.R, accentBrush.Color.G, accentBrush.Color.B))
                };
                catPill.Child = new TextBlock
                {
                    Text = item.CategoryLabel.ToUpperInvariant(),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = accentBrush
                };
                metaRow.Children.Add(catPill);

                if (!item.IsRead)
                {
                    var unreadPill = new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 8, 0),
                        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2563EB"))
                    };
                    unreadPill.Child = new TextBlock { Text = "MỚI", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
                    metaRow.Children.Add(unreadPill);
                }

                var timeText = new TextBlock { Text = item.CreatedAtDisplay, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
                timeText.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
                metaRow.Children.Add(timeText);
                bodyStack.Children.Add(metaRow);

                var titleText = new TextBlock
                {
                    Text = item.Title,
                    FontSize = 13,
                    FontWeight = item.IsRead ? FontWeights.SemiBold : FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                };
                titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
                bodyStack.Children.Add(titleText);

                var msgText = new TextBlock
                {
                    Text = item.Message,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                };
                msgText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                bodyStack.Children.Add(msgText);

                Grid.SetColumn(bodyStack, 1);
                cardGrid.Children.Add(bodyStack);

                var itemActions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                if (!string.IsNullOrWhiteSpace(item.TargetType))
                {
                    var openBtn = new Button
                    {
                        Content = "Đi tới →",
                        Height = 28,
                        Padding = new Thickness(10, 0, 10, 0),
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 0, 4)
                    };
                    if (Application.Current.TryFindResource("OutlineButton") is Style st) openBtn.Style = st;
                    openBtn.Click += async (_, _) =>
                    {
                        if (!item.IsRead)
                            await apiClient.MarkNotificationReadAsync(item.Id);
                        navigateTarget = item.TargetType;
                        dialog.DialogResult = true;
                        dialog.Close();
                    };
                    itemActions.Children.Add(openBtn);
                }

                if (!item.IsRead)
                {
                    var markBtn = new Button
                    {
                        Content = "Đã đọc",
                        Height = 26,
                        Padding = new Thickness(10, 0, 10, 0),
                        FontSize = 10.5
                    };
                    if (Application.Current.TryFindResource("OutlineButton") is Style st) markBtn.Style = st;
                    markBtn.Click += async (_, _) =>
                    {
                        markBtn.IsEnabled = false;
                        await apiClient.MarkNotificationReadAsync(item.Id);
                        await LoadFeedAsync();
                    };
                    itemActions.Children.Add(markBtn);
                }

                Grid.SetColumn(itemActions, 2);
                cardGrid.Children.Add(itemActions);

                card.Child = cardGrid;
                listPanel.Children.Add(card);
            }
        }

        foreach (var (btn, cat, onlyUnread) in filterButtons)
        {
            btn.Click += async (_, _) =>
            {
                activeCategory = cat;
                unreadOnly = onlyUnread;
                await LoadFeedAsync();
            };
        }

        scanBtn.Click += async (_, _) =>
        {
            scanBtn.IsEnabled = false;
            statusText.Text = "Đang quét công nợ quá hạn, tồn kho thấp, bảng lương chờ duyệt và Dead-Letter...";
            try
            {
                var summary = await apiClient.ScanOperationalAlertsAsync();
                if (summary is null)
                {
                    statusText.Text = apiClient.TakeLastApiError() ?? "Quét nhắc việc thất bại.";
                    return;
                }

                await LoadFeedAsync();
                statusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Quét xong: {0} công nợ quá hạn · {1} tồn kho thấp · {2} lương chờ duyệt · {3} DLQ · Tạo mới {4} thông báo.",
                    summary.DebtAlerts,
                    summary.InventoryAlerts,
                    summary.PayrollAlerts,
                    summary.DeadLetterAlerts,
                    summary.CreatedCount);
            }
            finally
            {
                scanBtn.IsEnabled = true;
            }
        };

        readAllBtn.Click += async (_, _) =>
        {
            readAllBtn.IsEnabled = false;
            try
            {
                await apiClient.MarkAllNotificationsReadAsync();
                await LoadFeedAsync();
            }
            finally
            {
                readAllBtn.IsEnabled = true;
            }
        };

        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var closeBtn = new Button { Content = "Đóng", Width = 96, Height = 34, IsCancel = true };
        if (Application.Current.TryFindResource("OutlineButton") is Style closeStyle) closeBtn.Style = closeStyle;
        footerButtons.Children.Add(closeBtn);

        DialogChrome.BuildModalShell(
            dialog,
            "Trung tâm Thông báo & Nhắc việc",
            "Cảnh báo công nợ quá hạn, tồn kho thấp, bảng lương chờ duyệt và đồng bộ dữ liệu",
            "\uEA8F",
            root,
            footerButtons);

        dialog.Loaded += async (_, _) => await LoadFeedAsync();
        dialog.ShowDialog();
        return navigateTarget;
    }
}
