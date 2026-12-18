using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Notifications.DTOs;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;

namespace InternalManagement.IntegrationTests;

public class AuditTrailAndNotificationsTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public AuditTrailAndNotificationsTests(CustomWebApplicationFactory factory)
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
    public async Task EmployeeCreateAndUpdate_ShouldAutomaticallyWriteBeforeAfterAuditLogs_AndExportCsv()
    {
        var admin = await LoginAsync("admin", "Admin@123456");
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1. Create employee
        var createRes = await admin.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: $"AUD-{suffix}",
            FullName: $"Nhân sự Audit {suffix}",
            Email: $"audit_{suffix}@moly.internal",
            Phone: "0909000111",
            Position: "Giảng viên",
            BaseSalary: 12_000_000m,
            Status: "Active",
            EmploymentType: EmploymentType.FULL_TIME,
            BankName: "MBBank",
            BankAccountNumber: "111222333",
            BankAccountHolder: "NHAN SU AUDIT"));
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createRes.Content.ReadFromJsonAsync<ApiResponse<EmployeeDto>>())!.Data!;

        // 2. Update salary & bank info
        var updateRes = await admin.PutAsJsonAsync($"/api/v1/employees/{created.Id}", new UpdateEmployeeRequest(
            FullName: created.FullName,
            Email: created.Email,
            Phone: created.Phone,
            Position: "Trưởng nhóm Giảng viên",
            BaseSalary: 15_500_000m,
            DepartmentId: created.DepartmentId,
            BusinessUnitId: created.BusinessUnitId,
            JoinedDate: created.JoinedDate,
            Status: "Active",
            EmploymentType: EmploymentType.FULL_TIME,
            BankName: "Vietcombank",
            BankAccountNumber: "999888777",
            BankAccountHolder: "NHAN SU AUDIT"));
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Query Audit Logs for Update on this Employee
        var logsRes = await admin.GetFromJsonAsync<ApiResponse<PaginatedResult<AuditLogItemDto>>>(
            $"/api/v1/audit-logs?entityName=Employee&action=Update&search={created.Id}");
        logsRes.Should().NotBeNull();
        logsRes!.Success.Should().BeTrue();
        var match = logsRes.Data!.Items.FirstOrDefault(x => x.EntityId == created.Id.ToString());
        match.Should().NotBeNull();
        match!.Username.Should().Be("admin");
        match.OldValues.Should().Contain("12000000");
        match.OldValues.Should().Contain("MBBank");
        match.NewValues.Should().Contain("15500000");
        match.NewValues.Should().Contain("Vietcombank");

        // 4. Verify CSV Export endpoint
        var csvRes = await admin.GetAsync($"/api/v1/audit-logs/export-csv?entityName=Employee&search={created.Id}");
        csvRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var csvText = await csvRes.Content.ReadAsStringAsync();
        csvText.Should().Contain("Employee");
        csvText.Should().Contain("15500000");
    }

    [Fact]
    public async Task OperationalAlertsScan_ShouldBeIdempotentPerDay_AndSupportMarkAsRead()
    {
        // Seed an unresolved Dead-Letter event so the scanner always detects at least 1 real alert
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            db.IntegrationDeadLetters.Add(new IntegrationDeadLetter
            {
                Id = Guid.NewGuid(),
                SourceSystem = "MolyCourse",
                EntityType = "Course",
                SourceId = $"dlq-{Guid.NewGuid():N}",
                ErrorCode = "TEST_ERR",
                ErrorMessage = "Simulated dead letter for Day 5 alert scanner",
                PayloadJson = "{}",
                Resolved = false,
                RetryCount = 1,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            db.BypassTenantFilter = false;
        }

        var admin = await LoginAsync("admin", "Admin@123456");

        // 1. First scan creates operational alert(s)
        var scan1Res = await admin.PostAsync("/api/v1/notifications/scan", null);
        scan1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var scan1 = (await scan1Res.Content.ReadFromJsonAsync<ApiResponse<AlertsScanResultDto>>())!.Data!;
        scan1.DeadLetterAlerts.Should().BeGreaterThanOrEqualTo(1);
        scan1.CreatedCount.Should().BeGreaterThanOrEqualTo(1);

        // 2. Second scan on the same day must be idempotent (0 duplicate alerts created)
        var scan2Res = await admin.PostAsync("/api/v1/notifications/scan", null);
        scan2Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var scan2 = (await scan2Res.Content.ReadFromJsonAsync<ApiResponse<AlertsScanResultDto>>())!.Data!;
        scan2.CreatedCount.Should().Be(0);

        // 3. Feed returns unread items
        var feed1 = (await admin.GetFromJsonAsync<ApiResponse<NotificationFeedDto>>("/api/v1/notifications?unreadOnly=true"))!.Data!;
        feed1.UnreadCount.Should().BeGreaterThanOrEqualTo(1);
        feed1.Items.Should().NotBeEmpty();

        // 4. Mark single item as read
        var firstId = feed1.Items[0].Id;
        var markOneRes = await admin.PostAsync($"/api/v1/notifications/{firstId}/read", null);
        markOneRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Mark all as read -> UnreadCount becomes 0
        var markAllRes = await admin.PostAsync("/api/v1/notifications/read-all", null);
        markAllRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var feedAfter = (await admin.GetFromJsonAsync<ApiResponse<NotificationFeedDto>>("/api/v1/notifications?unreadOnly=true"))!.Data!;
        feedAfter.UnreadCount.Should().Be(0);
    }
}
