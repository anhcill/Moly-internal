using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    // ── EdTech Course / Question Actions (Ngày 9 Core) ──

    private void CourseSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isUiReady) return;
        CourseSearchPlaceholder.Visibility = string.IsNullOrEmpty(CourseSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _ = DebounceSearchAsync("courses", "Đang tìm khóa học...", () => LoadCoursesAsync(CourseSearchBox.Text));
    }

    private void RefreshCourses_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải danh sách khóa học...", () => LoadCoursesAsync(CourseSearchBox.Text));
    private void RefreshSyncRuns_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải lịch sử đồng bộ và Dead-Letter...", () => LoadSyncRunsAsync());
    private void RefreshDeadLetters_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải Dead-Letter Queue...", LoadDeadLettersAsync);
    private void RefreshLmsIntegration_Click(object sender, RoutedEventArgs e) => _ = RunWithBusyAsync("Đang tải dữ liệu đồng bộ Web CSCA...", LoadLmsIntegrationAsync);

    private void LmsCourseMappingsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LmsCourseMappingsDataGrid.SelectedItem is not ApiClient.LmsCourseMappingItem mapping)
        {
            LmsSelectedCourseText.Text = "Chọn một khóa học từ bảng bên dưới";
            LmsSelectedCourseStatusBadge.Text = "Chưa chọn khóa học";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            LmsSelectedCourseErrorBorder.Visibility = Visibility.Collapsed;
            LmsSelectedCourseErrorText.Text = string.Empty;
            LmsExternalCourseIdBox.Text = string.Empty;
            LmsCourseSlugBox.Text = string.Empty;
            LmsCourseIdBox.Text = string.Empty;
            LmsEnableAccessCheckBox.IsChecked = false;
            return;
        }

        LmsSelectedCourseText.Text = mapping.CourseTitle;
        LmsSelectedCourseErrorText.Text = mapping.LastSyncError ?? string.Empty;
        LmsSelectedCourseErrorBorder.Visibility = string.IsNullOrWhiteSpace(mapping.LastSyncError)
            ? Visibility.Collapsed
            : Visibility.Visible;
        LmsExternalCourseIdBox.Text = mapping.ExternalCourseId ?? mapping.CourseSourceId;

        var existingSlug = mapping.LmsCourseSlug ?? mapping.CourseSlug;
        LmsCourseSlugBox.Text = !string.IsNullOrWhiteSpace(existingSlug) ? existingSlug : GenerateSlug(mapping.CourseTitle);
        LmsCourseIdBox.Text = mapping.LmsCourseId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        var isActive = string.Equals(mapping.Status, "Success", StringComparison.OrdinalIgnoreCase);
        var isSending = string.Equals(mapping.Status, "Processing", StringComparison.OrdinalIgnoreCase);
        LmsEnableAccessCheckBox.IsChecked = isActive || isSending;

        if (isActive)
        {
            LmsSelectedCourseStatusBadge.Text = "ĐÃ LIÊN KẾT - TỰ ĐỘNG";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
        }
        else if (isSending)
        {
            LmsSelectedCourseStatusBadge.Text = "ĐANG TỰ ĐỒNG BỘ";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(219, 234, 254));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(30, 64, 175));
        }
        else if (string.Equals(mapping.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            LmsSelectedCourseStatusBadge.Text = "ĐÃ LIÊN KẾT (CHƯA BẬT)";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
        }
        else if (string.Equals(mapping.Status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(mapping.Status, "DeadLetter", StringComparison.OrdinalIgnoreCase))
        {
            LmsSelectedCourseStatusBadge.Text = "CẦN SỬA LỖI ĐỒNG BỘ";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(254, 226, 226));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
        }
        else
        {
            LmsSelectedCourseStatusBadge.Text = "CHƯA LIÊN KẾT WEB";
            LmsSelectedCourseStatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            LmsSelectedCourseStatusBadge.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        }
    }

    private void AutoGenerateSlug_Click(object sender, RoutedEventArgs e)
    {
        if (LmsCourseMappingsDataGrid.SelectedItem is ApiClient.LmsCourseMappingItem mapping && !string.IsNullOrWhiteSpace(mapping.CourseTitle))
        {
            LmsCourseSlugBox.Text = GenerateSlug(mapping.CourseTitle);
            ShowToast("Đã tự động tạo đường dẫn slug chuẩn từ tên khóa học.");
        }
        else if (!string.IsNullOrWhiteSpace(LmsSelectedCourseText.Text) && LmsSelectedCourseText.Text != "Chọn một khóa học từ bảng bên dưới")
        {
            LmsCourseSlugBox.Text = GenerateSlug(LmsSelectedCourseText.Text);
            ShowToast("Đã tự động tạo đường dẫn slug chuẩn.");
        }
        else
        {
            ShowToast("Vui lòng click chọn một khóa học trong bảng trước khi tạo slug.");
        }
    }

    private static string GenerateSlug(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in normalized)
        {
            var uc = CharUnicodeInfo.GetUnicodeCategory(c);
            if (uc != UnicodeCategory.NonSpacingMark)
            {
                if (c == 'đ' || c == 'Đ') sb.Append('d');
                else sb.Append(c);
            }
        }
        var cleaned = Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant(), @"[^a-z0-9\s-]", "");
        cleaned = Regex.Replace(cleaned, @"\s+", "-").Trim('-');
        return cleaned;
    }

    private async void SaveLmsMapping_Click(object sender, RoutedEventArgs e)
        => await SaveLmsMappingAsync();

    private async Task<bool> SaveLmsMappingAsync(bool activateForSync = false)
    {
        if (LmsCourseMappingsDataGrid.SelectedItem is not ApiClient.LmsCourseMappingItem mapping)
        {
            ShowToast("Vui lòng chọn một khóa học từ danh sách trước khi lưu.", isError: true);
            return false;
        }

        long? lmsCourseId = null;
        var rawLmsCourseId = LmsCourseIdBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(rawLmsCourseId))
        {
            if (!long.TryParse(rawLmsCourseId, out var parsedLmsCourseId) || parsedLmsCourseId <= 0)
            {
                ShowToast("Mã số Web (LMS course ID) phải là số nguyên dương.", isError: true);
                return false;
            }

            lmsCourseId = parsedLmsCourseId;
        }

        var slug = LmsCourseSlugBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = GenerateSlug(mapping.CourseTitle);
            LmsCourseSlugBox.Text = slug;
        }

        var enableAccess = activateForSync || LmsEnableAccessCheckBox.IsChecked == true;
        if (enableAccess)
        {
            var confirmation = MessageBox.Show(
                $"Gửi khóa '{mapping.CourseTitle}' và {mapping.ClassCount} lớp sang Web CSCA Course?\n\nGiáo viên, khóa học, lớp và học viên có email sẽ được đưa vào hàng chờ đồng bộ. Quyền học chỉ kích hoạt sau khi Web nhận dữ liệu thành công.",
                "Xác nhận đồng bộ Web Course",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirmation != MessageBoxResult.Yes) return false;
        }

        var savedSuccessfully = false;
        await RunWithBusyAsync("Đang lưu cấu hình đồng bộ Web CSCA...", async () =>
        {
            var saved = await _apiClient.UpsertLmsCourseMappingAsync(
                mapping.CourseId,
                new ApiClient.LmsCourseMappingRequest(
                    string.IsNullOrWhiteSpace(LmsExternalCourseIdBox.Text) ? null : LmsExternalCourseIdBox.Text.Trim(),
                    lmsCourseId,
                    string.IsNullOrWhiteSpace(slug) ? null : slug,
                    enableAccess));
            if (saved is null)
                throw new InvalidOperationException("Không lưu được cấu hình liên kết Web. Vui lòng kiểm tra quyền thao tác hoặc thông tin mã/slug.");

            savedSuccessfully = true;
            ShowToast(enableAccess
                ? "Đã xếp khóa học, lớp và học viên vào hàng chờ gửi sang Web. Theo dõi trạng thái đồng bộ bên dưới."
                : "Đã lưu cấu hình liên kết (đang ở trạng thái tạm dừng cấp quyền).");
            await LoadLmsIntegrationAsync();
        });
        return savedSuccessfully;
    }

    private async void RetryLmsOutbox_Click(object sender, RoutedEventArgs e)
    {
        if (LmsOutboxDataGrid.SelectedItem is not ApiClient.LmsOutboxItem item)
        {
            ShowToast("Vui lòng chọn một dòng lệnh trong danh sách để thử lại.");
            return;
        }

        if (string.Equals(item.Status, "Success", StringComparison.OrdinalIgnoreCase))
        {
            ShowToast("Lệnh này đã được đồng bộ thành công sang Web, không cần thử lại.");
            return;
        }

        var confirmation = MessageBox.Show(
            $"Thử lại lệnh '{item.EventDisplayName}' sang Web CSCA Course?\n\nHệ thống sẽ đưa lệnh này trở lại hàng chờ để gửi sang Web.",
            "Xác nhận thử lại đồng bộ",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes) return;

        await RunWithBusyAsync("Đang đưa lệnh về hàng chờ gửi lại...", async () =>
        {
            if (!await _apiClient.RetryLmsOutboxAsync(item.Id))
                throw new InvalidOperationException("Không thể đưa lệnh LMS về hàng chờ.");

            ShowToast("Đã đưa lệnh về hàng chờ để gửi lại sang Web.");
            await LoadLmsIntegrationAsync();
        });
    }

    private async void DispatchLmsOutbox_Click(object sender, RoutedEventArgs e)
        => await SyncLmsNowAsync();

    private async Task SyncLmsNowAsync()
    {
        if (LmsCourseMappingsDataGrid.SelectedItem is not ApiClient.LmsCourseMappingItem)
        {
            ShowToast("Hãy chọn khóa học trong bảng để đồng bộ khóa và các lớp sang Web.", isError: true);
            return;
        }

        // Refresh the selected course and its classes even if a previous batch succeeded,
        // then immediately dispatch pending outbox commands so sync does not stay stuck when worker is off.
        if (!await SaveLmsMappingAsync(activateForSync: true)) return;

        await RunWithBusyAsync("Đang đẩy dữ liệu hàng chờ sang Web Course...", async () =>
        {
            var dispatch = await _apiClient.DispatchLmsOutboxAsync(batchSize: 50);
            await LoadLmsIntegrationAsync();
            if (dispatch is null)
            {
                ShowToast("Đã xếp hàng chờ LMS và yêu cầu gửi sang Web.");
                return;
            }

            if (dispatch.DeadLettered > 0 || dispatch.Retrying > 0)
            {
                ShowToast($"Đã gửi {dispatch.Succeeded}/{dispatch.Processed} lệnh sang Web ({dispatch.Retrying} thử lại, {dispatch.DeadLettered} lỗi).", isError: dispatch.Succeeded == 0);
            }
            else
            {
                ShowToast($"Đồng bộ Web Course hoàn tất: {dispatch.Succeeded}/{dispatch.Processed} lệnh thành công.");
            }
        });
    }

    private async void RetryDeadLetter_Click(object sender, RoutedEventArgs e)
    {
        if (ViewSyncContainer.SelectedDeadLetter is not { } deadLetter)
        {
            ShowToast("Vui lòng chọn một bản ghi Dead-Letter trước khi retry.");
            return;
        }

        var confirmation = MessageBox.Show(
            $"Retry bản ghi '{deadLetter.SourceId}' từ {deadLetter.SourceSystem}?\nHệ thống sẽ xử lý lại dữ liệu đã lưu.",
            "Xác nhận retry Dead-Letter",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirmation != MessageBoxResult.Yes) return;

        await RunWithBusyAsync("Đang retry bản ghi Dead-Letter...", async () =>
        {
            var success = await _apiClient.RetryDeadLetterAsync(deadLetter.Id);
            if (!success)
            {
                await LoadSyncRunsAsync();
                throw new InvalidOperationException("Chưa xử lý được bản ghi. Hãy kiểm tra lỗi và đồng bộ lại từ nguồn.");
            }

            ShowToast("Retry Dead-Letter thành công.");
            await LoadSyncRunsAsync();
        });
    }

    private void ExportSyncRuns_Click(object sender, RoutedEventArgs e)
    {
        var rows = ViewSyncContainer.Runs.ToList();
        ExportCsv(
            "Xuất lịch sử đồng bộ",
            "lich-su-dong-bo.csv",
            ["Nguồn", "Loại thực thể", "Bắt đầu", "Kết thúc", "Đã đọc", "Đã ghi", "Bỏ qua", "Lỗi", "Trạng thái", "Chi tiết lỗi"],
            rows.Select(item => new[]
            {
                item.SourceSystem,
                item.EntityType,
                ToVnExportTime(item.StartedAt).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                item.CompletedAt.HasValue ? ToVnExportTime(item.CompletedAt.Value).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture) : string.Empty,
                item.RecordsRead.ToString(CultureInfo.InvariantCulture),
                item.RecordsWritten.ToString(CultureInfo.InvariantCulture),
                item.RecordsSkipped.ToString(CultureInfo.InvariantCulture),
                item.RecordsFailed.ToString(CultureInfo.InvariantCulture),
                item.StatusLabel,
                item.ErrorMessage ?? string.Empty
            }));
    }

    private void ExportInventory_Click(object sender, RoutedEventArgs e)
    {
        var rows = InventoryBalancesDataGrid.Items.OfType<ApiClient.InventoryBalanceItem>().ToList();
        ExportCsv(
            "Xuất tồn kho",
            "ton-kho.csv",
            ["Mã SKU", "Sản phẩm", "Màu", "Cỡ", "Tồn thực tế", "Đang giữ", "Khả dụng", "Cập nhật lúc"],
            rows.Select(item => new[]
            {
                item.Sku,
                item.ProductName ?? string.Empty,
                item.Color ?? string.Empty,
                item.Size ?? string.Empty,
                item.OnHandQuantity.ToString(CultureInfo.InvariantCulture),
                item.ReservedQuantity.ToString(CultureInfo.InvariantCulture),
                item.AvailableQuantity.ToString(CultureInfo.InvariantCulture),
                ToVnExportTime(item.LastUpdated).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture)
            }));
    }

    private void ExportCsv(string title, string defaultFileName, IReadOnlyList<string> headers, IEnumerable<IEnumerable<string>> rows)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = title,
            FileName = defaultFileName,
            Filter = "Tệp CSV UTF-8 (*.csv)|*.csv|Tất cả tệp (*.*)|*.*",
            AddExtension = true,
            OverwritePrompt = true
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var materializedRows = rows.Select(row => row.ToArray()).ToList();
            var builder = new StringBuilder();
            builder.AppendLine(string.Join(",", headers.Select(CsvEscape)));
            foreach (var row in materializedRows)
            {
                builder.AppendLine(string.Join(",", row.Select(CsvEscape)));
            }

            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            ShowToast($"Đã xuất {materializedRows.Count:N0} dòng ra {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex)
        {
            ShowToast($"Không thể xuất file: {ToFriendlyError(ex)}", isError: true);
        }
    }

    private static DateTime ToVnExportTime(DateTime value)
        => value.Kind == DateTimeKind.Local ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc).AddHours(7);

    private static string CsvEscape(string? value)
    {
        value ??= string.Empty;
        if (value.Length > 0 && (value[0] is '=' or '+' or '@' || (value[0] == '-' && !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))))
            value = "'" + value;
        return value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
    }

    private async void CreateCourseDialog_Click(object sender, RoutedEventArgs e)
    {
        if (!CscaCourseDialog.TryShowCreate(this, _cachedCourses, out var dialogResult) || dialogResult is null)
            return;

        await RunWithBusyAsync("Đang tạo khóa học mới...", async () =>
        {
            var success = await _apiClient.CreateCourseAsync(dialogResult.Title, dialogResult.Price, dialogResult.Description);
            if (success)
            {
                MessageBox.Show($"Tạo thành công khóa học: '{dialogResult.Title}'!", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadCoursesAsync();
                await LoadDashboardMetricsAsync();
            }
            else
            {
                MessageBox.Show("Tạo khóa học thất bại. Bạn có quyền Courses.Manage không?", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        });
    }

    private async void EditCourseDialog_Click(object sender, RoutedEventArgs e)
    {
        if (CoursesDataGrid.SelectedItem is not ApiClient.CourseItem course)
        {
            ShowToast("Vui lòng chọn một khóa học cần sửa.");
            return;
        }

        if (!CscaCourseDialog.TryShowEdit(this, _cachedCourses, course, out var dialogResult) || dialogResult is null)
            return;

        await RunWithBusyAsync("Đang cập nhật khóa học...", async () =>
        {
            var success = await _apiClient.UpdateCourseAsync(
                course.Id,
                dialogResult.Title,
                dialogResult.Price,
                dialogResult.Description,
                dialogResult.Status,
                dialogResult.Slug);
            if (success)
            {
                MessageBox.Show($"Cập nhật thành công khóa học: '{dialogResult.Title}'!", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadCoursesAsync();
                await LoadDashboardMetricsAsync();
            }
            else
            {
                MessageBox.Show("Cập nhật khóa học thất bại. Vui lòng kiểm tra kết nối hoặc quyền hạn.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        });
    }

    private async void DeleteCourse_Click(object sender, RoutedEventArgs e)
    {
        if (CoursesDataGrid.SelectedItem is not ApiClient.CourseItem course)
        {
            ShowToast("Vui lòng chọn một khóa học cần xóa.");
            return;
        }

        var confirmation = MessageBox.Show(
            $"Bạn có chắc chắn muốn xóa khóa học '{course.Title}' (Mã: {course.CourseSourceId})?\nLưu ý: Không thể xóa khóa học đang có lớp học hoạt động.",
            "Xác nhận xóa khóa học",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirmation != MessageBoxResult.Yes) return;

        await RunWithBusyAsync("Đang xóa khóa học...", async () =>
        {
            var success = await _apiClient.DeleteCourseAsync(course.Id);
            if (success)
            {
                MessageBox.Show($"Đã xóa khóa học: '{course.Title}'.", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadCoursesAsync();
                await LoadDashboardMetricsAsync();
            }
            else
            {
                MessageBox.Show("Không thể xóa khóa học. Khóa học có thể đang chứa lớp học hoạt động hoặc bạn không có quyền Courses.Manage.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        });
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T parent) return parent;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void CoursesDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
        var course = row?.Item as ApiClient.CourseItem ?? CoursesDataGrid.SelectedItem as ApiClient.CourseItem;
        if (course != null)
        {
            FilterClassesByCourse(course);
        }
    }

    private void ViewCourseClasses_Click(object sender, RoutedEventArgs e)
    {
        if (CoursesDataGrid.SelectedItem is ApiClient.CourseItem course)
        {
            FilterClassesByCourse(course);
        }
        else
        {
            ShowToast("Vui lòng chọn một khóa học.");
        }
    }

    private void FilterClassesBySelectedCourse()
    {
        if (CoursesDataGrid.SelectedItem is ApiClient.CourseItem course)
        {
            FilterClassesByCourse(course);
        }
        else
        {
            ShowToast("Vui lòng chọn một khóa học.");
        }
    }

    private void FilterClassesByCourse(ApiClient.CourseItem course)
    {
        _selectedCourseFilterId = course.Id;
        _selectedCourseFilterTitle = course.Title;

        CourseModuleTabControl.SelectedItem = TabItemClasses;
        SyncCourseNavigationSelection(1);

        if (CscaCourseFilterComboBox.ItemsSource is IEnumerable<CourseFilterOption> options)
        {
            var match = options.FirstOrDefault(o => o.Id == course.Id);
            if (match != null)
            {
                CscaCourseFilterComboBox.SelectedItem = match;
            }
        }

        if (_allCscaClasses.Count == 0)
        {
            _ = LoadCscaClassesAsync();
        }
        else
        {
            EnsureNonEmptyCscaModeForCurrentScope();
            ApplyCscaClassFilter();
            ApplyCscaFinanceFilter();
        }
    }

    private void EnsureNonEmptyCscaModeForCurrentScope()
    {
        var scoped = _allCscaClasses.AsEnumerable();
        if (_selectedCourseFilterId.HasValue)
        {
            var course = _cachedCourses.FirstOrDefault(c => c.Id == _selectedCourseFilterId.Value);
            var title = course?.Title ?? _selectedCourseFilterTitle;
            if (!string.IsNullOrEmpty(title))
            {
                scoped = scoped.Where(c => c.CourseId == _selectedCourseFilterId.Value ||
                    string.Equals(c.CourseTitle, title, StringComparison.OrdinalIgnoreCase));
            }
        }

        var list = scoped.ToList();
        if (list.Count == 0) return;

        var currentMode = CscaClassTypeFilterComboBox?.SelectedIndex ?? 1;
        var currentHasRows = currentMode switch
        {
            1 => list.Any(IsLiveCscaClass),
            2 => list.Any(IsRecordCscaClass),
            3 => list.Any(IsTrialCscaClass),
            _ => true
        };
        if (currentHasRows) return;

        if (list.Any(IsLiveCscaClass)) SelectCscaClassMode(1);
        else if (list.Any(IsTrialCscaClass)) SelectCscaClassMode(3);
        else if (list.Any(IsRecordCscaClass)) SelectCscaClassMode(2);
        else SelectCscaClassMode(0);
    }

    private void SelectCscaClassMode(int modeIndex)
    {
        _isCscaFilterSyncing = true;
        try
        {
            if (CscaClassTypeFilterComboBox != null)
            {
                CscaClassTypeFilterComboBox.SelectedIndex = modeIndex;
            }

            if (CscaTabLiveButton != null) CscaTabLiveButton.IsChecked = modeIndex == 1;
            if (CscaTabRecordButton != null) CscaTabRecordButton.IsChecked = modeIndex == 2;
            if (CscaTabTrialButton != null) CscaTabTrialButton.IsChecked = modeIndex == 3;
            if (CscaTabAllButton != null) CscaTabAllButton.IsChecked = modeIndex == 0;
        }
        finally
        {
            _isCscaFilterSyncing = false;
        }
    }

    private void ClearCscaCourseFilter_Click(object sender, RoutedEventArgs e)
    {
        _selectedCourseFilterId = null;
        _selectedCourseFilterTitle = null;
        _isCscaFilterSyncing = true;
        try
        {
            CscaCourseFilterComboBox.SelectedIndex = 0;
            CscaFinanceCourseFilterComboBox.SelectedIndex = 0;
        }
        finally
        {
            _isCscaFilterSyncing = false;
        }
        ApplyCscaClassFilter();
        ApplyCscaFinanceFilter();
    }

    private bool _isCscaFilterSyncing;
    private string? _selectedCscaSubjectCode;
    private string? _selectedCscaBatch;

    private void SelectCscaSubjectTab(string? subjectCode)
    {
        _selectedCscaSubjectCode = string.IsNullOrWhiteSpace(subjectCode) ? null : subjectCode;
        _isCscaFilterSyncing = true;
        try
        {
            if (CscaSubjectTabAllButton != null) CscaSubjectTabAllButton.IsChecked = string.IsNullOrWhiteSpace(_selectedCscaSubjectCode);
            if (CscaSubjectTabMathButton != null) CscaSubjectTabMathButton.IsChecked = _selectedCscaSubjectCode == CscaCatalogHelper.SubjectMath;
            if (CscaSubjectTabPhysicsButton != null) CscaSubjectTabPhysicsButton.IsChecked = _selectedCscaSubjectCode == CscaCatalogHelper.SubjectPhysics;
            if (CscaSubjectTabChemistryButton != null) CscaSubjectTabChemistryButton.IsChecked = _selectedCscaSubjectCode == CscaCatalogHelper.SubjectChemistry;
            if (CscaSubjectTabChineseSciButton != null) CscaSubjectTabChineseSciButton.IsChecked = _selectedCscaSubjectCode == CscaCatalogHelper.SubjectChineseSci;
            if (CscaSubjectTabChineseSocButton != null) CscaSubjectTabChineseSocButton.IsChecked = _selectedCscaSubjectCode == CscaCatalogHelper.SubjectChineseSoc;
        }
        finally
        {
            _isCscaFilterSyncing = false;
        }
    }

    private void CscaSubjectTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isCscaFilterSyncing) return;
        if (sender is RadioButton rb)
        {
            var tag = rb.Tag as string;
            _selectedCscaSubjectCode = string.IsNullOrWhiteSpace(tag) ? null : tag;
            ApplyCscaClassFilter();
        }
    }

    private void CscaBatchFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _isCscaFilterSyncing) return;
        var selected = CscaBatchFilterComboBox.SelectedItem as string;
        _selectedCscaBatch = string.IsNullOrWhiteSpace(selected) || selected == "Tất cả đợt" ? null : selected;
        ApplyCscaClassFilter();
    }

    private void CscaCourseFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateCscaCourseFilter(CscaCourseFilterComboBox, CscaFinanceCourseFilterComboBox);

    private void CscaFinanceCourseFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateCscaCourseFilter(CscaFinanceCourseFilterComboBox, CscaCourseFilterComboBox);

    private void CscaClassTypeFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _isCscaFilterSyncing) return;
        SelectCscaClassMode(CscaClassTypeFilterComboBox.SelectedIndex);
        ApplyCscaClassFilter();
    }

    private void CscaClassModeTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _isCscaFilterSyncing) return;
        var modeIndex = sender == CscaTabLiveButton ? 1
            : sender == CscaTabRecordButton ? 2
            : sender == CscaTabTrialButton ? 3
            : 0;
        _isCscaFilterSyncing = true;
        try
        {
            if (CscaClassTypeFilterComboBox != null && CscaClassTypeFilterComboBox.SelectedIndex != modeIndex)
            {
                CscaClassTypeFilterComboBox.SelectedIndex = modeIndex;
            }
        }
        finally
        {
            _isCscaFilterSyncing = false;
        }
        ApplyCscaClassFilter();
    }

    private void UpdateCscaCourseFilter(ComboBox source, ComboBox target)
    {
        if (!_isUiReady || _isCscaFilterSyncing || source.SelectedItem is not CourseFilterOption opt) return;
        _selectedCourseFilterId = opt.Id;
        _selectedCourseFilterTitle = opt.Id.HasValue ? opt.Title : null;
        _isCscaFilterSyncing = true;
        try
        {
            if ((target.SelectedItem as CourseFilterOption)?.Id != opt.Id)
            {
                if (opt.Id.HasValue) target.SelectedValue = opt.Id.Value;
                else target.SelectedIndex = 0;
            }
        }
        finally
        {
            _isCscaFilterSyncing = false;
        }
        if (_selectedCourseFilterId.HasValue)
        {
            EnsureNonEmptyCscaModeForCurrentScope();
        }
        ApplyCscaClassFilter();
        ApplyCscaFinanceFilter();
    }

    private void CourseModuleTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, CourseModuleTabControl)) return;

        if (e.Source is not TabControl tabControl) return;
        if (tabControl.SelectedItem is TabItem selectedTab)
        {
            if (selectedTab == TabItemClasses)
            {
                if (_allCscaClasses.Count == 0)
                {
                    _ = LoadCscaClassesAsync();
                }
            }
            else if (selectedTab == TabItemClassFinance)
            {
                _ = LoadCscaFinanceAsync();
            }
            SyncCourseNavigationSelection(tabControl.SelectedIndex);
        }
    }

    private void CscaMolyTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, CscaMolyTabControl)) return;
        SyncCscaMolyNavigationSelection(CscaMolyTabControl.SelectedIndex);
        if (CscaMolyTabControl.SelectedItem == TabItemMolyVip)
        {
            CscaMolyVipTabView.Configure(_apiClient, (msg, isErr) => SetViewStatus(msg, isErr));
            _ = CscaMolyVipTabView.EnsureLoadedAsync();
        }
    }

    private async void CreateQuestionDialog_Click(object sender, RoutedEventArgs e)
    {
        if (!PromptDialog.TryShow(this, "Tạo câu hỏi trắc nghiệm mới", new[]
        {
            new PromptField("bank", "Ngân hàng câu hỏi", "CSCA Bank"),
            new PromptField("subject", "Môn học", "CSCA"),
            new PromptField("topic", "Chủ đề", "Tổng hợp"),
            new PromptField("difficulty", "Độ khó", "Medium", Options: new[]
            {
                new PromptOption("Easy", "Easy (Dễ)"),
                new PromptOption("Medium", "Medium (Trung bình)"),
                new PromptOption("Hard", "Hard (Khó)")
            }),
            new PromptField("content", "Nội dung câu hỏi"),
            new PromptField("choiceA", "Đáp án A"),
            new PromptField("choiceB", "Đáp án B"),
            new PromptField("choiceC", "Đáp án C", IsRequired: false),
            new PromptField("choiceD", "Đáp án D", IsRequired: false),
            new PromptField("correct", "Đáp án đúng", "A", Options: new[]
            {
                new PromptOption("A", "Đáp án A"),
                new PromptOption("B", "Đáp án B"),
                new PromptOption("C", "Đáp án C"),
                new PromptOption("D", "Đáp án D")
            }),
            new PromptField("explanation", "Giải thích đáp án", IsRequired: false),
            new PromptField("tags", "Thẻ (phân tách bằng dấu phẩy)", IsRequired: false)
        }, out var values)) return;

        var choices = new List<(string Label, string ContentHtml, bool IsCorrect, int OrderIndex)>
        {
            ("A", values["choiceA"].Trim(), values["correct"] == "A", 0),
            ("B", values["choiceB"].Trim(), values["correct"] == "B", 1)
        };
        if (!string.IsNullOrWhiteSpace(values["choiceC"]))
            choices.Add(("C", values["choiceC"].Trim(), values["correct"] == "C", 2));
        if (!string.IsNullOrWhiteSpace(values["choiceD"]))
            choices.Add(("D", values["choiceD"].Trim(), values["correct"] == "D", 3));

        if (!choices.Any(c => c.IsCorrect))
        {
            ShowToast("Đáp án đúng phải thuộc các đáp án đã nhập nội dung.", isError: true);
            return;
        }

        var tags = (values["tags"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        await RunWithBusyAsync("Đang tạo câu hỏi mới...", async () =>
        {
            var created = await _apiClient.CreateQuestionAsync(
                values["bank"].Trim(),
                values["subject"].Trim(),
                values["topic"].Trim(),
                values["difficulty"],
                values["content"].Trim(),
                string.IsNullOrWhiteSpace(values["explanation"]) ? null : values["explanation"].Trim(),
                choices,
                tags);
            if (!created)
                throw new InvalidOperationException("Không thể tạo câu hỏi. Vui lòng kiểm tra quyền Questions.Manage và dữ liệu nhập.");

            ShowToast("Đã tạo câu hỏi mới thành công (trạng thái Draft).");
            await LoadQuestionsAsync(ViewQuestionsContainer.SearchText);
        });
    }

    private async void PublishQuestion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Guid versionId)
        {
            var res = MessageBox.Show(
                "Bạn có chắc chắn muốn phê duyệt và xuất bản câu hỏi này vào ngân hàng đề thi chính thức?",
                "Xác Nhận Xuất Bản",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                btn.IsEnabled = false;
                var success = await _apiClient.PublishQuestionVersionAsync(versionId, "Đã phê duyệt xuất bản từ WPF Desktop Client.");
                if (success)
                {
                    MessageBox.Show("Xuất bản câu hỏi thành công! Trạng thái đã chuyển sang Published.", "Thành Công", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadQuestionsAsync(ViewQuestionsContainer.SearchText);
                }
                else
                {
                    MessageBox.Show("Xuất bản thất bại. Bạn cần có quyền Questions.Publish.", "Quyền Hạn", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                btn.IsEnabled = true;
            }
        }
    }

}
