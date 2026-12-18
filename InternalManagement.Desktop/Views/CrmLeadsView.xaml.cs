using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class CrmLeadsView : UserControl
{
    private ApiClient? _apiClient;
    private Action<string, bool>? _statusCallback;
    private string _businessSegment = "TECHNOLOGY_EDUCATION";
    private bool _dueTodayOnly;
    private bool _isInitializingFilters;
    private List<ApiClient.CrmLeadItem> _leads = [];
    private List<ApiClient.EmployeeItem> _employees = [];
    private List<ApiClient.CscaClassItem> _cscaClasses = [];

    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public sealed record FilterOption(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    private static readonly (string Key, string Title, string HexColor)[] KanbanStages =
    [
        ("New", "Mới", "#3B82F6"),
        ("Contacted", "Đang tư vấn", "#8B5CF6"),
        ("TrialScheduled", "Học thử", "#F59E0B"),
        ("Quoted", "Báo giá", "#06B6D4"),
        ("Won", "Chốt thành công", "#10B981"),
        ("Lost", "Thất bại", "#EF4444")
    ];

    public CrmLeadsView()
    {
        InitializeComponent();
        InitializeFilters();
    }

    public void Configure(ApiClient apiClient, string businessSegment, Action<string, bool>? statusCallback = null)
    {
        _apiClient = apiClient;
        _businessSegment = string.Equals(businessSegment, "FASHION", StringComparison.OrdinalIgnoreCase)
            ? "FASHION"
            : "TECHNOLOGY_EDUCATION";
        _statusCallback = statusCallback;

        var isFashion = _businessSegment == "FASHION";
        KpiSegmentHintText.Text = isFashion ? "Mảng Thời trang" : "Mảng Công nghệ - Giáo dục";
        ConvertLeadButton.Content = isFashion ? "🛍 Chốt đơn Thời trang" : "🎓 Chốt vào lớp CSCA";
    }

    public async Task LoadWorkspaceAsync(bool includeLookups = true)
    {
        if (_apiClient is null) return;

        RefreshButton.IsEnabled = false;
        try
        {
            if (includeLookups)
            {
                var empTask = _apiClient.GetEmployeesAsync(pageSize: 200);
                var classesTask = _businessSegment == "TECHNOLOGY_EDUCATION"
                    ? _apiClient.GetCscaClassesAsync(pageSize: 200)
                    : Task.FromResult<ApiClient.PaginatedData<ApiClient.CscaClassItem>?>(null);

                await Task.WhenAll(empTask, classesTask);
                _employees = empTask.Result?.Items?.ToList() ?? [];
                _cscaClasses = classesTask.Result?.Items?.ToList() ?? [];
            }

            var leadsTask = _apiClient.GetCrmLeadsAsync(
                businessSegment: _businessSegment,
                stage: SelectedStageFilter,
                source: SelectedSourceFilter,
                followUpTodayOnly: _dueTodayOnly,
                search: SearchBox.Text?.Trim(),
                pageIndex: 1,
                pageSize: 150);

            var analyticsTask = _apiClient.GetCrmAnalyticsAsync(businessSegment: _businessSegment);
            await Task.WhenAll(leadsTask, analyticsTask);

            if (leadsTask.Result is null)
            {
                var err = _apiClient.TakeLastApiError() ?? "Không thể tải danh sách khách tiềm năng CRM.";
                _statusCallback?.Invoke(err, true);
                SelectedLeadMetaText.Text = err;
                return;
            }

            _leads = leadsTask.Result.Items?.ToList() ?? [];
            LeadsDataGrid.ItemsSource = _leads;
            RenderKanbanBoard();

            if (analyticsTask.Result is { } analytics)
            {
                ApplyAnalytics(analytics);
            }
            else
            {
                KpiTotalLeadsText.Text = _leads.Count.ToString(CultureInfo.InvariantCulture);
                KpiDueTodayText.Text = _leads.Count(l => l.IsDueToday).ToString(CultureInfo.InvariantCulture);
                KpiWonLeadsText.Text = _leads.Count(l => l.Stage == "Won").ToString(CultureInfo.InvariantCulture);
            }

            if (_leads.Count > 0)
            {
                LeadsDataGrid.SelectedIndex = 0;
                await LoadSelectedLeadActivitiesAsync(_leads[0]);
            }
            else
            {
                ActivitiesDataGrid.ItemsSource = Array.Empty<ApiClient.CrmLeadActivityItem>();
                SelectedLeadTitleText.Text = "Chưa có khách tiềm năng nào phù hợp";
                SelectedLeadMetaText.Text = "Bấm \"+ Thêm Lead\" để bắt đầu quản lý phễu bán hàng.";
            }
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    public void SetPreviewData(
        IReadOnlyList<ApiClient.CrmLeadItem> leads,
        IReadOnlyList<ApiClient.CrmLeadActivityItem> activities,
        ApiClient.CrmAnalyticsItem analytics,
        int selectedTabIndex = 0)
    {
        _leads = leads.ToList();
        LeadsDataGrid.ItemsSource = _leads;
        ApplyAnalytics(analytics);
        RenderKanbanBoard();

        if (_leads.Count > 0)
        {
            LeadsDataGrid.SelectedIndex = 0;
            var first = _leads[0];
            SelectedLeadTitleText.Text = $"{first.LeadCode} · {first.FullName} ({first.StageLabel})";
            SelectedLeadMetaText.Text = $"{first.ContactSummary} · Nguồn: {first.Source} · Sale: {first.SaleDisplay}";
        }

        ActivitiesDataGrid.ItemsSource = activities;
        CrmTabControl.SelectedIndex = Math.Clamp(selectedTabIndex, 0, 2);
    }

    private void ApplyAnalytics(ApiClient.CrmAnalyticsItem analytics)
    {
        KpiTotalLeadsText.Text = analytics.TotalLeads.ToString("#,##0", ViCulture);
        KpiPipelineValueText.Text = "Giá trị phễu: " + analytics.TotalPipelineValue.ToString("#,##0", ViCulture) + " đ";
        KpiDueTodayText.Text = analytics.DueTodayCount.ToString("#,##0", ViCulture);
        KpiWonLeadsText.Text = analytics.WonLeads.ToString("#,##0", ViCulture);
        KpiConversionRateText.Text = string.Format(CultureInfo.InvariantCulture, "Tỷ lệ chuyển đổi: {0:0.0}%", analytics.ConversionRatePercent);
        KpiWonValueText.Text = analytics.TotalWonValue.ToString("#,##0", ViCulture) + " đ";

        SourceAnalyticsGrid.ItemsSource = analytics.BySource;
        SaleLeaderboardGrid.ItemsSource = analytics.BySaleEmployee;
    }

    private void RenderKanbanBoard()
    {
        KanbanBoardGrid.Children.Clear();

        foreach (var (stageKey, stageTitle, hexColor) in KanbanStages)
        {
            var stageLeads = _leads.Where(l => string.Equals(l.Stage, stageKey, StringComparison.OrdinalIgnoreCase)).ToList();
            var stageTotal = stageLeads.Sum(l => l.EstimatedValue);
            var accentBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor));

            var columnBorder = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8),
                Margin = new Thickness(3, 0, 3, 0),
                BorderThickness = new Thickness(1)
            };
            columnBorder.SetResourceReference(Border.BackgroundProperty, "CardAltBgBrush");
            columnBorder.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

            var colGrid = new Grid();
            colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Column Header
            var headerPanel = new StackPanel { Margin = new Thickness(2, 0, 2, 8) };
            headerPanel.Children.Add(new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(2),
                Background = accentBrush,
                Margin = new Thickness(0, 0, 0, 7)
            });

            var titleRow = new DockPanel();
            var countBadge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1, 7, 1),
                Background = new SolidColorBrush(Color.FromArgb(40, accentBrush.Color.R, accentBrush.Color.G, accentBrush.Color.B)),
                Child = new TextBlock
                {
                    Text = stageLeads.Count.ToString(CultureInfo.InvariantCulture),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = accentBrush
                }
            };
            DockPanel.SetDock(countBadge, Dock.Right);
            titleRow.Children.Add(countBadge);

            var titleTb = new TextBlock
            {
                Text = stageTitle,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
            titleRow.Children.Add(titleTb);
            headerPanel.Children.Add(titleRow);

            var valTb = new TextBlock
            {
                Text = stageTotal > 0 ? stageTotal.ToString("#,##0", ViCulture) + " đ" : "0 đ",
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0)
            };
            valTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
            headerPanel.Children.Add(valTb);

            Grid.SetRow(headerPanel, 0);
            colGrid.Children.Add(headerPanel);

            // Scrollable Cards
            var sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var cardsStack = new StackPanel();
            foreach (var lead in stageLeads)
            {
                cardsStack.Children.Add(BuildKanbanCard(lead, accentBrush));
            }
            sv.Content = cardsStack;
            Grid.SetRow(sv, 1);
            colGrid.Children.Add(sv);

            columnBorder.Child = colGrid;
            KanbanBoardGrid.Children.Add(columnBorder);
        }
    }

    private Border BuildKanbanCard(ApiClient.CrmLeadItem lead, SolidColorBrush accentBrush)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 8, 9, 8),
            Margin = new Thickness(0, 0, 0, 7),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderLightBrush");

        var stack = new StackPanel();

        var topRow = new DockPanel();
        var srcTb = new TextBlock { Text = lead.Source, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = accentBrush };
        DockPanel.SetDock(srcTb, Dock.Right);
        topRow.Children.Add(srcTb);

        var codeTb = new TextBlock { Text = lead.LeadCode, FontSize = 9.5 };
        codeTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
        topRow.Children.Add(codeTb);
        stack.Children.Add(topRow);

        var nameTb = new TextBlock
        {
            Text = lead.FullName,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 2)
        };
        nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextDarkBrush");
        stack.Children.Add(nameTb);

        var infoTb = new TextBlock
        {
            Text = $"{lead.InterestLabel}" + (!string.IsNullOrWhiteSpace(lead.Phone) ? $" · {lead.Phone}" : string.Empty),
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap
        };
        infoTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        stack.Children.Add(infoTb);

        var footerRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var valueTb = new TextBlock
        {
            Text = lead.EstimatedValueDisplay,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981")),
            VerticalAlignment = VerticalAlignment.Center
        };
        footerRow.Children.Add(valueTb);

        var nextStage = GetNextStage(lead.Stage);
        if (nextStage is not null)
        {
            var advanceBtn = new Button
            {
                Content = "→ Bước kế",
                Height = 22,
                Padding = new Thickness(7, 0, 7, 0),
                FontSize = 10,
                Cursor = Cursors.Hand
            };
            if (Application.Current.TryFindResource("OutlineButton") is Style st) advanceBtn.Style = st;
            advanceBtn.Click += async (_, _) =>
            {
                if (_apiClient is null) return;
                var updated = await _apiClient.UpdateCrmLeadStageAsync(lead.Id, nextStage, "Chuyển nhanh trên bảng Kanban");
                if (updated is not null)
                {
                    _statusCallback?.Invoke($"Đã chuyển {lead.FullName} sang {updated.StageLabel}.", false);
                    await LoadWorkspaceAsync(includeLookups: false);
                }
            };
            DockPanel.SetDock(advanceBtn, Dock.Right);
            footerRow.Children.Add(advanceBtn);
        }
        stack.Children.Add(footerRow);

        card.Child = stack;
        return card;
    }

    private static string? GetNextStage(string stage) => stage switch
    {
        "New" => "Contacted",
        "Contacted" => "TrialScheduled",
        "TrialScheduled" => "Quoted",
        "Quoted" => "Won",
        _ => null
    };

    private void InitializeFilters()
    {
        _isInitializingFilters = true;
        try
        {
            StageFilterCombo.ItemsSource = new[]
            {
                new FilterOption("Tất cả giai đoạn", null),
                new FilterOption("Mới", "New"),
                new FilterOption("Đang tư vấn", "Contacted"),
                new FilterOption("Học thử", "TrialScheduled"),
                new FilterOption("Báo giá", "Quoted"),
                new FilterOption("Chốt thành công", "Won"),
                new FilterOption("Thất bại", "Lost")
            };
            StageFilterCombo.SelectedIndex = 0;

            SourceFilterCombo.ItemsSource = new[]
            {
                new FilterOption("Tất cả nguồn", null),
                new FilterOption("Facebook", "Facebook"),
                new FilterOption("TikTok", "TikTok"),
                new FilterOption("Zalo", "Zalo"),
                new FilterOption("Website", "Website"),
                new FilterOption("Giới thiệu (Referral)", "Referral"),
                new FilterOption("Trực tiếp (WalkIn)", "WalkIn")
            };
            SourceFilterCombo.SelectedIndex = 0;
        }
        finally
        {
            _isInitializingFilters = false;
        }
    }

    private string? SelectedStageFilter => (StageFilterCombo.SelectedItem as FilterOption)?.Value;
    private string? SelectedSourceFilter => (SourceFilterCombo.SelectedItem as FilterOption)?.Value;
    private ApiClient.CrmLeadItem? SelectedLead => LeadsDataGrid.SelectedItem as ApiClient.CrmLeadItem;

    private async Task LoadSelectedLeadActivitiesAsync(ApiClient.CrmLeadItem lead)
    {
        SelectedLeadTitleText.Text = $"{lead.LeadCode} · {lead.FullName} ({lead.StageLabel})";
        SelectedLeadMetaText.Text = $"{lead.ContactSummary} · Nguồn: {lead.Source} · Sale: {lead.SaleDisplay}" +
                                    (!string.IsNullOrWhiteSpace(lead.Notes) ? $" · {lead.Notes}" : string.Empty);

        if (_apiClient is null) return;
        var detail = await _apiClient.GetCrmLeadDetailAsync(lead.Id);
        ActivitiesDataGrid.ItemsSource = detail?.Activities ?? Array.Empty<ApiClient.CrmLeadActivityItem>();
    }

    private async void LeadsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedLead is { } lead)
            await LoadSelectedLeadActivitiesAsync(lead);
    }

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingFilters || _apiClient is null) return;
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void ToggleDueToday_Click(object sender, RoutedEventArgs e)
    {
        _dueTodayOnly = !_dueTodayOnly;
        UpdateDueTodayButtonStyle();
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void KpiDueToday_Click(object sender, MouseButtonEventArgs e)
    {
        _dueTodayOnly = true;
        UpdateDueTodayButtonStyle();
        CrmTabControl.SelectedIndex = 0;
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private void UpdateDueTodayButtonStyle()
    {
        if (Application.Current.TryFindResource(_dueTodayOnly ? "PrimaryGradientButton" : "OutlineButton") is Style st)
            DueTodayFilterButton.Style = st;
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadWorkspaceAsync(includeLookups: true);
    }

    private async void AddLead_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null) return;
        var owner = Window.GetWindow(this)!;
        var fields = BuildLeadFormFields(existing: null);

        if (!PromptDialog.TryShow(owner, "Thêm khách hàng tiềm năng (Lead)", fields, out var values))
            return;

        var payload = BuildLeadPayload(values);
        var created = await _apiClient.CreateCrmLeadAsync(payload);
        if (created is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Thêm Lead thất bại.", true);
            return;
        }

        _statusCallback?.Invoke($"Đã thêm Lead {created.LeadCode} — {created.FullName}.", false);
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void EditLead_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SelectedLead is not { } lead) return;
        var owner = Window.GetWindow(this)!;
        var fields = BuildLeadFormFields(existing: lead);

        if (!PromptDialog.TryShow(owner, $"Sửa Lead {lead.LeadCode}", fields, out var values))
            return;

        var payload = BuildLeadPayload(values);
        var updated = await _apiClient.UpdateCrmLeadAsync(lead.Id, payload);
        if (updated is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Cập nhật Lead thất bại.", true);
            return;
        }

        _statusCallback?.Invoke($"Đã cập nhật Lead {updated.LeadCode}.", false);
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void LogActivity_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SelectedLead is not { } lead) return;
        var owner = Window.GetWindow(this)!;

        var fields = new PromptField[]
        {
            new("type", "Kênh liên hệ", InitialValue: "Call", IsRequired: true, Options:
            [
                new PromptOption("Call", "Gọi điện thoại"),
                new PromptOption("Zalo", "Nhắn tin Zalo / Facebook"),
                new PromptOption("Email", "Gửi Email"),
                new PromptOption("Note", "Ghi chú nội bộ")
            ]),
            new("content", "Nội dung tư vấn / phản hồi", InitialValue: "", IsRequired: true, IsMultiline: true),
            new("followUp", "Hẹn gọi lại (dd/MM/yyyy HH:mm — để trống nếu không đổi)",
                InitialValue: DateTime.Now.AddDays(1).ToString("dd/MM/yyyy 09:00", CultureInfo.InvariantCulture),
                IsRequired: false)
        };

        if (!PromptDialog.TryShow(owner, $"Ghi chăm sóc · {lead.FullName}", fields, out var values))
            return;

        DateTime? nextFollowUp = TryParseVnDateTime(values.GetValueOrDefault("followUp"));
        var saved = await _apiClient.AddCrmLeadActivityAsync(
            lead.Id,
            values.GetValueOrDefault("type") ?? "Note",
            values.GetValueOrDefault("content") ?? string.Empty,
            nextFollowUp);

        if (saved is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Lưu lịch sử chăm sóc thất bại.", true);
            return;
        }

        _statusCallback?.Invoke($"Đã ghi lịch sử chăm sóc cho {lead.FullName}.", false);
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void ChangeStage_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SelectedLead is not { } lead) return;
        var owner = Window.GetWindow(this)!;

        var fields = new PromptField[]
        {
            new("stage", "Giai đoạn mới", InitialValue: lead.Stage, IsRequired: true, Options:
            [
                new PromptOption("New", "Mới"),
                new PromptOption("Contacted", "Đang tư vấn"),
                new PromptOption("TrialScheduled", "Học thử"),
                new PromptOption("Quoted", "Báo giá"),
                new PromptOption("Won", "Chốt thành công"),
                new PromptOption("Lost", "Thất bại")
            ]),
            new("note", "Ghi chú chuyển bước", InitialValue: "", IsRequired: false),
            new("lostReason", "Lý do thất bại (chỉ khi chọn Thất bại)", InitialValue: "", IsRequired: false)
        };

        if (!PromptDialog.TryShow(owner, $"Chuyển giai đoạn · {lead.FullName}", fields, out var values))
            return;

        var updated = await _apiClient.UpdateCrmLeadStageAsync(
            lead.Id,
            values.GetValueOrDefault("stage") ?? lead.Stage,
            values.GetValueOrDefault("note"),
            values.GetValueOrDefault("lostReason"));

        if (updated is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Chuyển giai đoạn thất bại.", true);
            return;
        }

        _statusCallback?.Invoke($"Đã chuyển {lead.FullName} sang {updated.StageLabel}.", false);
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void ConvertLead_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SelectedLead is not { } lead) return;
        var owner = Window.GetWindow(this)!;

        if (_businessSegment == "FASHION")
        {
            var fashionFields = new PromptField[]
            {
                new("orderNumber", "Mã đơn hàng (hoặc để hệ thống tự gán)", InitialValue: $"SO-{lead.LeadCode}", IsRequired: false),
                new("value", "Giá trị đơn hàng thực tế (VND)", InitialValue: lead.EstimatedValue.ToString("0", CultureInfo.InvariantCulture), IsRequired: true),
                new("commissionRate", "Tỷ lệ hoa hồng Sale (% — để 0 nếu không tính)", InitialValue: "5", IsRequired: false),
                new("notes", "Ghi chú chốt đơn", InitialValue: "", IsRequired: false)
            };

            if (!PromptDialog.TryShow(owner, $"Chốt đơn Thời trang · {lead.FullName}", fashionFields, out var vals))
                return;

            decimal.TryParse(vals.GetValueOrDefault("value"), NumberStyles.Any, CultureInfo.InvariantCulture, out var actualVal);
            decimal.TryParse(vals.GetValueOrDefault("commissionRate"), NumberStyles.Any, CultureInfo.InvariantCulture, out var commRate);

            var res = await _apiClient.ConvertCrmLeadToSalesOrderAsync(lead.Id, new
            {
                OrderNumber = vals.GetValueOrDefault("orderNumber"),
                ActualOrderValue = actualVal,
                CommissionRatePercent = commRate > 0 ? commRate : (decimal?)null,
                Notes = vals.GetValueOrDefault("notes")
            });

            if (res is null)
            {
                _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Chốt đơn thất bại.", true);
                return;
            }

            _statusCallback?.Invoke($"Đã chốt đơn cho {lead.FullName}" + (res.CommissionAmount > 0 ? $" · Hoa hồng {res.CommissionAmount:N0} đ" : string.Empty), false);
            await LoadWorkspaceAsync(includeLookups: false);
            return;
        }

        if (_cscaClasses.Count == 0)
        {
            _statusCallback?.Invoke("Chưa có lớp học CSCA nào để ghi danh. Vui lòng tạo lớp trước.", true);
            return;
        }

        var classOptions = _cscaClasses
            .Select(c => new PromptOption(c.Id.ToString("D"), $"{c.Code} — {c.Name} ({c.TuitionFee:N0} đ)"))
            .ToArray();

        var cscaFields = new PromptField[]
        {
            new("classId", "Chọn lớp học CSCA *", InitialValue: classOptions[0].Value, IsRequired: true, Options: classOptions),
            new("paidAmount", "Số tiền đã đóng (VND)", InitialValue: lead.EstimatedValue.ToString("0", CultureInfo.InvariantCulture), IsRequired: false),
            new("discountAmount", "Giảm học phí (VND)", InitialValue: "0", IsRequired: false),
            new("commissionRate", "Hoa hồng Sale (% — tự đổ sang kỳ lương)", InitialValue: "5", IsRequired: false),
            new("notes", "Ghi chú ghi danh", InitialValue: $"Chuyển từ CRM {lead.LeadCode}", IsRequired: false)
        };

        if (!PromptDialog.TryShow(owner, $"Chốt vào lớp CSCA · {lead.FullName}", cscaFields, out var cscaVals))
            return;

        if (!Guid.TryParse(cscaVals.GetValueOrDefault("classId"), out var classId))
            return;

        decimal.TryParse(cscaVals.GetValueOrDefault("paidAmount"), NumberStyles.Any, CultureInfo.InvariantCulture, out var paid);
        decimal.TryParse(cscaVals.GetValueOrDefault("discountAmount"), NumberStyles.Any, CultureInfo.InvariantCulture, out var discount);
        decimal.TryParse(cscaVals.GetValueOrDefault("commissionRate"), NumberStyles.Any, CultureInfo.InvariantCulture, out var rate);

        var converted = await _apiClient.ConvertCrmLeadToCscaStudentAsync(lead.Id, new
        {
            ClassId = classId,
            PaidAmount = paid,
            PaymentStatus = paid > 0 ? 2 : 0,
            DiscountAmount = discount,
            CommissionRatePercent = rate > 0 ? rate : (decimal?)null,
            Notes = cscaVals.GetValueOrDefault("notes")
        });

        if (converted is null)
        {
            _statusCallback?.Invoke(_apiClient.TakeLastApiError() ?? "Chốt học viên vào lớp CSCA thất bại.", true);
            return;
        }

        _statusCallback?.Invoke($"Đã ghi danh {lead.FullName} vào lớp CSCA thành công" +
            (converted.CommissionAmount > 0 ? $" · Hoa hồng Sale {converted.CommissionAmount:N0} đ." : "."), false);
        await LoadWorkspaceAsync(includeLookups: false);
    }

    private async void DeleteLead_Click(object sender, RoutedEventArgs e)
    {
        if (_apiClient is null || SelectedLead is not { } lead) return;
        if (MessageBox.Show($"Xác nhận xóa khách tiềm năng '{lead.FullName}' ({lead.LeadCode})?", "Xóa Lead CRM", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        if (await _apiClient.DeleteCrmLeadAsync(lead.Id))
        {
            _statusCallback?.Invoke($"Đã xóa Lead {lead.LeadCode}.", false);
            await LoadWorkspaceAsync(includeLookups: false);
        }
    }

    private PromptField[] BuildLeadFormFields(ApiClient.CrmLeadItem? existing)
    {
        var saleOptions = new List<PromptOption> { new("", "-- Chưa phân công --") };
        saleOptions.AddRange(_employees.Select(emp => new PromptOption(emp.Id.ToString("D"), $"{emp.FullName} ({emp.EmployeeCode})")));

        var defaultInterest = _businessSegment == "FASHION" ? "FASHION_ORDER" : "CSCA_CLASS";

        return
        [
            new("fullName", "Họ và tên khách hàng *", InitialValue: existing?.FullName ?? string.Empty, IsRequired: true),
            new("phone", "Số điện thoại", InitialValue: existing?.Phone ?? string.Empty, IsRequired: false),
            new("email", "Email", InitialValue: existing?.Email ?? string.Empty, IsRequired: false),
            new("source", "Nguồn khách hàng", InitialValue: existing?.Source ?? "Facebook", IsRequired: true, Options:
            [
                new PromptOption("Facebook", "Facebook"),
                new PromptOption("TikTok", "TikTok"),
                new PromptOption("Zalo", "Zalo"),
                new PromptOption("Website", "Website"),
                new PromptOption("Referral", "Giới thiệu (Referral)"),
                new PromptOption("WalkIn", "Khách vãng lai (WalkIn)")
            ]),
            new("interestType", "Nhu cầu quan tâm", InitialValue: existing?.InterestType ?? defaultInterest, IsRequired: true, Options:
            [
                new PromptOption("CSCA_CLASS", "Lớp học CSCA"),
                new PromptOption("MOCK_INTERVIEW", "Mock Interview"),
                new PromptOption("FASHION_ORDER", "Đơn hàng Thời trang")
            ]),
            new("subjectCode", "Môn học / Sản phẩm quan tâm", InitialValue: existing?.InterestedSubjectCode ?? string.Empty, IsRequired: false),
            new("stage", "Giai đoạn", InitialValue: existing?.Stage ?? "New", IsRequired: true, Options:
            [
                new PromptOption("New", "Mới"),
                new PromptOption("Contacted", "Đang tư vấn"),
                new PromptOption("TrialScheduled", "Học thử"),
                new PromptOption("Quoted", "Báo giá"),
                new PromptOption("Won", "Chốt thành công"),
                new PromptOption("Lost", "Thất bại")
            ]),
            new("assignedEmployeeId", "Nhân viên Sale phụ trách", InitialValue: existing?.AssignedEmployeeId?.ToString("D") ?? string.Empty, IsRequired: false, Options: saleOptions.ToArray()),
            new("estimatedValue", "Giá trị dự kiến (VND)", InitialValue: (existing?.EstimatedValue ?? 0m).ToString("0", CultureInfo.InvariantCulture), IsRequired: false),
            new("nextFollowUp", "Hẹn gọi lại (dd/MM/yyyy HH:mm)",
                InitialValue: existing?.NextFollowUpAt?.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? DateTime.Now.AddHours(3).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
                IsRequired: false),
            new("notes", "Ghi chú", InitialValue: existing?.Notes ?? string.Empty, IsRequired: false, IsMultiline: true)
        ];
    }

    private object BuildLeadPayload(IReadOnlyDictionary<string, string> values)
    {
        decimal.TryParse(values.GetValueOrDefault("estimatedValue"), NumberStyles.Any, CultureInfo.InvariantCulture, out var estVal);
        Guid? empId = Guid.TryParse(values.GetValueOrDefault("assignedEmployeeId"), out var parsedEmp) ? parsedEmp : null;

        return new
        {
            FullName = values.GetValueOrDefault("fullName") ?? string.Empty,
            Phone = values.GetValueOrDefault("phone"),
            Email = values.GetValueOrDefault("email"),
            Source = values.GetValueOrDefault("source") ?? "Facebook",
            InterestType = values.GetValueOrDefault("interestType") ?? (_businessSegment == "FASHION" ? "FASHION_ORDER" : "CSCA_CLASS"),
            InterestedSubjectCode = values.GetValueOrDefault("subjectCode"),
            Stage = values.GetValueOrDefault("stage") ?? "New",
            AssignedEmployeeId = empId,
            EstimatedValue = estVal,
            NextFollowUpAt = TryParseVnDateTime(values.GetValueOrDefault("nextFollowUp")),
            Notes = values.GetValueOrDefault("notes"),
            BusinessSegment = _businessSegment
        };
    }

    private static DateTime? TryParseVnDateTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string[] formats = ["dd/MM/yyyy HH:mm", "dd/MM/yyyy", "yyyy-MM-dd HH:mm", "yyyy-MM-dd"];
        if (DateTime.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return DateTime.SpecifyKind(parsed.AddHours(-7), DateTimeKind.Utc);
        }
        return null;
    }
}
