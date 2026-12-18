using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;

namespace InternalManagement.IntegrationTests;

public class HrAdvancedAndSelfServiceTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public HrAdvancedAndSelfServiceTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> LoginAsync(string username, string password)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.Data!.AccessToken);
        return client;
    }

    [Fact]
    public async Task LeaveApprovalOtPayrollVnTaxAndSelfService_ShouldWorkEndToEnd()
    {
        var admin = await LoginAsync("admin", "Admin@123456");
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1. Create a User account + linked Full-Time Employee with BHXH & 1 dependent
        var roles = (await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles"))!.Data!;
        var empRole = roles.First(r => r.Code == "Employee");
        var username = $"emp_{suffix}";
        const string password = "StrongEmp#Password2026!";

        var userRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: $"{username}@moly.internal",
            FullName: $"Nhân viên Tự Phục Vụ {suffix}",
            PhoneNumber: "0905111222",
            Password: password,
            DefaultBusinessUnitId: null,
            RoleIds: [empRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        userRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdUser = (await userRes.Content.ReadFromJsonAsync<ApiResponse<CreateUserResponse>>())!.Data!.User;

        var empRes = await admin.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: $"HR7-{suffix}",
            FullName: $"Nhân viên Tự Phục Vụ {suffix}",
            Email: $"{username}@moly.internal",
            Phone: "0905111222",
            Position: "Chuyên viên Vận hành",
            BaseSalary: 25_000_000m,
            Status: "Active",
            EmploymentType: EmploymentType.FULL_TIME,
            UserId: createdUser.Id,
            HasSocialInsurance: true,
            InsuranceSalaryBase: 25_000_000m,
            DependentsCount: 1));
        empRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var employee = (await empRes.Content.ReadFromJsonAsync<ApiResponse<EmployeeDto>>())!.Data!;

        // 2. Employee Self-Service: update own bank details, submit Leave & OT requests
        var meClient = await LoginAsync(username, password);

        var bankRes = await meClient.PutAsJsonAsync("/api/v1/me/bank-details", new SelfUpdateBankDetailsRequest(
            BankName: "MBBank",
            BankAccountNumber: "0905111222",
            BankAccountHolder: "NHAN VIEN TU PHUC VU"));
        bankRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var myProfile = (await bankRes.Content.ReadFromJsonAsync<ApiResponse<SelfProfileDto>>())!.Data!;
        myProfile.BankName.Should().Be("MBBank");
        myProfile.HasSocialInsurance.Should().BeTrue();

        var workMonthStart = new DateOnly(2026, 11, 1);
        var workMonthEnd = new DateOnly(2026, 11, 30);

        var leaveRes = await meClient.PostAsJsonAsync("/api/v1/me/leave-requests", new SelfCreateLeaveRequestDto(
            LeaveType: "Annual",
            StartDate: new DateOnly(2026, 11, 10),
            EndDate: new DateOnly(2026, 11, 11),
            TotalDays: 2m,
            Reason: "Nghỉ phép năm việc gia đình"));
        leaveRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var leave = (await leaveRes.Content.ReadFromJsonAsync<ApiResponse<LeaveRequestDto>>())!.Data!;

        var otRes = await meClient.PostAsJsonAsync("/api/v1/me/overtime-requests", new SelfCreateOvertimeRequestDto(
            WorkDate: new DateOnly(2026, 11, 14),
            Hours: 4m,
            Multiplier: 2.0m,
            Reason: "Tăng ca cuối tuần chuẩn bị khai giảng CSCA"));
        otRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var ot = (await otRes.Content.ReadFromJsonAsync<ApiResponse<OvertimeRequestDto>>())!.Data!;

        // 3. HR approves Leave (syncs Attendance) & OT
        var approveLeaveRes = await admin.PostAsync($"/api/v1/hr/leave-requests/{leave.Id}/approve", null);
        approveLeaveRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var approveOtRes = await admin.PostAsync($"/api/v1/hr/overtime-requests/{ot.Id}/approve", null);
        approveOtRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify AttendanceRecord was auto-synced from approved Leave
        var myAtt = (await meClient.GetFromJsonAsync<ApiResponse<IReadOnlyList<AttendanceRecordDto>>>(
            "/api/v1/me/attendance?from=2026-11-01&to=2026-11-30"))!.Data!;
        myAtt.Should().Contain(a => a.Date == new DateOnly(2026, 11, 10) && a.Status == "Leave");
        myAtt.Should().Contain(a => a.Date == new DateOnly(2026, 11, 11) && a.Status == "Leave");

        // 4. Create Payroll Period (using distinct month 2026-11) + seed 22 Present days for full base salary -> Calculate
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            var companyId = employee.CompanyId;
            for (var day = 1; day <= 24; day++)
            {
                if (day is 10 or 11) continue; // leave days already created
                db.AttendanceRecords.Add(new Domain.Entities.HrPayroll.AttendanceRecord
                {
                    CompanyId = companyId,
                    BusinessUnitId = employee.BusinessUnitId,
                    EmployeeId = employee.Id,
                    Date = new DateOnly(2026, 11, day),
                    WorkHours = 8m,
                    Status = "Present"
                });
            }
            // Ensure other active full-time employees also have attendance in this month (payroll calculation guard)
            var otherFullTimers = await db.Employees
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.Status == "Active" && e.EmploymentType == EmploymentType.FULL_TIME && e.Id != employee.Id)
                .ToListAsync();
            foreach (var other in otherFullTimers)
            {
                db.AttendanceRecords.Add(new Domain.Entities.HrPayroll.AttendanceRecord
                {
                    CompanyId = companyId,
                    BusinessUnitId = other.BusinessUnitId,
                    EmployeeId = other.Id,
                    Date = new DateOnly(2026, 11, 2),
                    WorkHours = 8m,
                    Status = "Present"
                });
            }
            await db.SaveChangesAsync();
            db.BypassTenantFilter = false;
        }

        var periodRes = await admin.PostAsJsonAsync("/api/v1/payroll/periods", new CreatePayrollPeriodRequest(
            Name: $"Kỳ lương Test HR7 {suffix}",
            StartDate: workMonthStart,
            EndDate: workMonthEnd));
        periodRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var period = (await periodRes.Content.ReadFromJsonAsync<ApiResponse<PayrollPeriodDto>>())!.Data!;

        var calcRes = await admin.PostAsync($"/api/v1/payroll/periods/{period.Id}/calculate", null);
        calcRes.StatusCode.Should().Be(HttpStatusCode.OK, await calcRes.Content.ReadAsStringAsync());

        // 5. Employee views own payslip via Self-Service & verifies OT + BHXH + PIT!
        var mySlips = (await meClient.GetFromJsonAsync<ApiResponse<IReadOnlyList<PayslipDto>>>("/api/v1/me/payslips"))!.Data!;
        var slip = mySlips.FirstOrDefault(s => s.PayrollPeriodId == period.Id);
        slip.Should().NotBeNull();
        slip!.OvertimePay.Should().BeGreaterThan(1_000_000m); // 25M / 176 * 4 * 2.0 ≈ 1,136,364 đ
        slip.SocialInsuranceEmployee.Should().Be(2_625_000m); // 10.5% of 25M
        slip.SocialInsuranceEmployer.Should().Be(5_375_000m); // 21.5% of 25M
        slip.PersonalIncomeTax.Should().BeGreaterThan(400_000m);
        slip.NetSalary.Should().BeLessThan(slip.TotalIncome);

        // 6. Create an expiring EmployeeContract (expires in 15 days) and verify endpoint returns IsExpiringSoon = true
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var contractRes = await admin.PostAsJsonAsync("/api/v1/hr/contracts", new CreateEmployeeContractRequest(
            EmployeeId: employee.Id,
            ContractNumber: $"HDLD-TEST-{suffix}",
            ContractType: "FixedTerm",
            StartDate: today.AddMonths(-11),
            EndDate: today.AddDays(15),
            SignedSalary: 25_000_000m,
            Status: "Active",
            Notes: "Hợp đồng sắp hết hạn test"));
        contractRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var contract = (await contractRes.Content.ReadFromJsonAsync<ApiResponse<EmployeeContractDto>>())!.Data!;
        contract.IsExpiringSoon.Should().BeTrue();
        contract.DaysRemaining.Should().Be(15);
    }
}
