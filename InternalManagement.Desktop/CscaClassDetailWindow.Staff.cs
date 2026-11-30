using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop;

public partial class CscaClassDetailWindow
{
    private async void AddTeacher_Click(object sender, RoutedEventArgs e)
    {
        var employees = await _apiClient.GetEmployeesAsync(pageSize: 200);
        var activeEmployees = employees?.Items
            .Where(emp => string.Equals(emp.Status, "Active", StringComparison.OrdinalIgnoreCase))
            .OrderBy(emp => emp.FullName)
            .ToList() ?? [];
        if (activeEmployees.Count == 0)
        {
            MessageBox.Show(this, "Chưa có nhân sự đang hoạt động để phân công. Hãy tạo hồ sơ nhân sự trước.", "Chưa có nhân sự", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var assignedIds = _detail?.Staff.Select(item => item.EmployeeId).ToHashSet() ?? [];
        var unassignedEmployees = activeEmployees
            .Where(employee => !assignedIds.Contains(employee.Id))
            .ToList();
        var employeeById = unassignedEmployees.ToDictionary(employee => employee.Id.ToString(), StringComparer.OrdinalIgnoreCase);
        var options = unassignedEmployees
            .Select(employee =>
            {
                var rateText = employee.PartTimeUnitRate.GetValueOrDefault() > 0m
                    ? $" · {employee.PartTimeUnitRate.GetValueOrDefault():N0} đ/h"
                    : string.Empty;
                var deptText = string.IsNullOrWhiteSpace(employee.DepartmentName)
                    ? string.Empty
                    : $" ({employee.DepartmentName})";
                return new PromptOption(
                    employee.Id.ToString(),
                    $"{employee.FullName} — {employee.EmployeeCode}{rateText}{deptText}");
            })
            .ToList();
        if (options.Count == 0)
        {
            ShowInvalid("Tất cả nhân sự đang hoạt động hiện đã được phân công vào lớp này.");
            return;
        }

        if (!PromptDialog.TryShow(this, "Phân công giáo viên / trợ giảng / mentor", new[]
        {
            new PromptField("employeeId", "Nhân sự", Options: options),
            new PromptField("role", "Vai trò", "Teacher", Options: RoleOptions()),
            new PromptField(
                "rate",
                "Mức lương lớp / giờ (VND — tự lấy theo hệ thống Internal)",
                ValueDependOnKey: "employeeId",
                ValueFactory: empId => employeeById.TryGetValue(empId, out var emp) && emp.PartTimeUnitRate.GetValueOrDefault() > 0m
                    ? emp.PartTimeUnitRate!.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                    : "0"),
            new PromptField("notes", "Ghi chú", IsRequired: false)
        }, out var values)) return;

        if (!Guid.TryParse(values["employeeId"], out var employeeId))
        {
            ShowInvalid("Nhân sự không hợp lệ.");
            return;
        }
        if (!TryMoney(values["rate"], out var rate) || rate < 0)
        {
            ShowInvalid("Mức thù lao phải là số không âm.");
            return;
        }

        await SaveAsync(
            () => _apiClient.AssignStaffAsync(_classId, employeeId, values["role"], rate, values["notes"]),
            "Đã phân công giáo viên / nhân sự thành công.");
    }

    private async void EditTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (TeachersDataGrid.SelectedItem is not TeacherRow teacher)
        {
            ShowInvalid("Hãy chọn một giáo viên / nhân sự cần sửa.");
            return;
        }

        var initialRate = teacher.CompensationRate;
        if (initialRate <= 0m)
        {
            try
            {
                var emp = await _apiClient.GetEmployeeAsync(teacher.EmployeeId);
                if (emp?.PartTimeUnitRate is > 0m)
                    initialRate = emp.PartTimeUnitRate.Value;
            }
            catch { }
        }

        if (!PromptDialog.TryShow(this, $"Sửa phân công — {teacher.EmployeeName}", new[]
        {
            new PromptField("role", "Vai trò", teacher.RoleInClass, Options: RoleOptions()),
            new PromptField("rate", "Mức lương lớp / giờ (VND; 0 = dùng theo hồ sơ NV Internal)", initialRate.ToString("0", System.Globalization.CultureInfo.InvariantCulture)),
            new PromptField("notes", "Ghi chú", teacher.Notes, IsRequired: false)
        }, out var values)) return;

        if (!TryMoney(values["rate"], out var rate) || rate < 0)
        {
            ShowInvalid("Mức thù lao phải là số không âm.");
            return;
        }

        await SaveAsync(
            () => _apiClient.UpdateCscaStaffAsync(_classId, teacher.Id, values["role"], rate, values["notes"]),
            "Đã cập nhật phân công giảng dạy thành công.");
    }

    private void TeachersDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TeachersDataGrid.SelectedItem is TeacherRow)
            EditTeacher_Click(sender, e);
    }

    private async void RemoveTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (TeachersDataGrid.SelectedItem is not TeacherRow teacher)
        {
            ShowInvalid("Hãy chọn một giáo viên / nhân sự cần hủy phân công.");
            return;
        }

        if (MessageBox.Show(this, $"Hủy phân công '{teacher.EmployeeName}' khỏi lớp?", "Xác nhận", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        await SaveAsync(
            () => _apiClient.RemoveCscaStaffAsync(_classId, teacher.Id),
            "Đã hủy phân công giáo viên / nhân sự.");
    }

}
