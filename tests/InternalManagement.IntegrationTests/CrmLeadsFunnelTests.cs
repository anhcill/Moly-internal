using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.Crm.DTOs;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;

namespace InternalManagement.IntegrationTests;

public class CrmLeadsFunnelTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public CrmLeadsFunnelTests(CustomWebApplicationFactory factory)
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
    public async Task CrmLead_CreateLogActivityFollowUpConvertToCscaClass_ShouldEnrollStudentCreateCommissionAndUpdateAnalytics()
    {
        var admin = await LoginAsync("admin", "Admin@123456");
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1. Create a Sale Employee
        var empRes = await admin.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: $"SALE-{suffix}",
            FullName: $"Nguyễn Sale {suffix}",
            Email: $"sale_{suffix}@moly.internal",
            Phone: "0912345678",
            Position: "Chuyên viên Tư vấn Tuyển sinh",
            BaseSalary: 10_000_000m,
            Status: "Active",
            EmploymentType: EmploymentType.FULL_TIME));
        empRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var saleEmployee = (await empRes.Content.ReadFromJsonAsync<ApiResponse<EmployeeDto>>())!.Data!;

        // 2. Ensure a CSCA Course, CSCA Class, and Draft PayrollPeriod exist
        Guid courseId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            var company = await db.Companies.FirstAsync();
            var cscaBu = await db.BusinessUnits.FirstOrDefaultAsync(b => b.CompanyId == company.Id && b.Code == "CSCA");

            var course = new Course
            {
                Id = Guid.NewGuid(),
                CompanyId = company.Id,
                BusinessUnitId = cscaBu?.Id,
                CourseSourceId = $"CSCA-CRM-{suffix}",
                Title = $"Khóa CSCA Toán CRM {suffix}",
                Price = 6_500_000m,
                Status = "Published"
            };
            db.Courses.Add(course);
            courseId = course.Id;

            var vnToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var start = new DateOnly(vnToday.Year, vnToday.Month, 1);
            var end = start.AddMonths(1).AddDays(-1);
            var hasOpenPeriod = await db.PayrollPeriods.AnyAsync(p =>
                p.CompanyId == company.Id && (p.Status == PayrollStatus.Draft || p.Status == PayrollStatus.Calculated));
            if (!hasOpenPeriod)
            {
                db.PayrollPeriods.Add(new PayrollPeriod
                {
                    Id = Guid.NewGuid(),
                    CompanyId = company.Id,
                    BusinessUnitId = cscaBu?.Id,
                    Name = $"Kỳ lương Tháng {vnToday.Month:00}/{vnToday.Year}",
                    StartDate = start,
                    EndDate = end,
                    Status = PayrollStatus.Draft
                });
            }

            await db.SaveChangesAsync();
            db.BypassTenantFilter = false;
        }

        var classRes = await admin.PostAsJsonAsync("/api/v1/csca/classes", new CreateCscaClassRequest(
            Code: $"CSCA-CRM-{suffix}",
            Name: $"Toán CSCA CRM {suffix}",
            Batch: "Tháng 12/2026",
            Schedule: "T2-T4 19:30",
            TuitionFee: 6_500_000m,
            CourseId: courseId));
        classRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var cscaClass = (await classRes.Content.ReadFromJsonAsync<ApiResponse<CscaClassDto>>())!.Data!;

        // 3. Create CRM Lead
        var createLeadRes = await admin.PostAsJsonAsync("/api/v1/crm/leads", new CreateCrmLeadRequest(
            FullName: $"Học viên Tiềm Năng {suffix}",
            Phone: "0988777666",
            Email: $"lead_{suffix}@gmail.com",
            Source: "Facebook",
            InterestType: "CSCA_CLASS",
            InterestedSubjectCode: "TOAN",
            Stage: "New",
            AssignedEmployeeId: saleEmployee.Id,
            EstimatedValue: 6_500_000m,
            Notes: "Inbox fanpage hỏi lớp Toán CSCA",
            BusinessSegment: "TECHNOLOGY_EDUCATION"));
        createLeadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var lead = (await createLeadRes.Content.ReadFromJsonAsync<ApiResponse<CrmLeadDto>>())!.Data!;
        lead.Stage.Should().Be("New");
        lead.LeadCode.Should().StartWith("LD-");

        // 4. Log consultation activity with today's follow-up
        var actRes = await admin.PostAsJsonAsync($"/api/v1/crm/leads/{lead.Id}/activities", new AddCrmLeadActivityRequest(
            ActivityType: "Zalo",
            Content: "Đã gửi lộ trình học và hẹn học thử tối mai",
            NextFollowUpAt: DateTime.UtcNow));
        actRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Verify "Cần gọi hôm nay" filter finds the lead and auto-moved to Contacted
        var todayRes = await admin.GetFromJsonAsync<ApiResponse<PaginatedResult<CrmLeadDto>>>(
            $"/api/v1/crm/leads?businessSegment=TECHNOLOGY_EDUCATION&followUpTodayOnly=true&search={lead.LeadCode}");
        todayRes!.Data!.Items.Should().ContainSingle(x => x.Id == lead.Id && x.Stage == "Contacted");

        // 6. Advance to TrialScheduled
        var stageRes = await admin.PatchAsJsonAsync($"/api/v1/crm/leads/{lead.Id}/stage", new UpdateCrmLeadStageRequest(
            Stage: "TrialScheduled",
            Note: "Đã xếp lịch học thử"));
        stageRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 7. Convert Lead -> CSCA Student with 5% Sale Commission
        var convertRes = await admin.PostAsJsonAsync($"/api/v1/crm/leads/{lead.Id}/convert-to-csca-student", new ConvertLeadToCscaStudentRequest(
            ClassId: cscaClass.Id,
            PaidAmount: 6_500_000m,
            PaymentStatus: PaymentStatus.Paid,
            DiscountAmount: 0m,
            CommissionRatePercent: 5m,
            Notes: "Chốt lớp Toán CSCA full học phí"));
        convertRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var converted = (await convertRes.Content.ReadFromJsonAsync<ApiResponse<CrmConvertResultDto>>())!.Data!;
        converted.Lead.Stage.Should().Be("Won");
        converted.ConvertedEntityType.Should().Be("CscaClassStudent");
        converted.CommissionAmount.Should().Be(325_000m);
        converted.CommissionWorkEntryId.Should().NotBeNull();

        // 8. Verify student exists in CSCA Class detail
        var classDetail = (await admin.GetFromJsonAsync<ApiResponse<CscaClassDetailDto>>($"/api/v1/csca/classes/{cscaClass.Id}"))!.Data!;
        classDetail.Students.Should().Contain(s => s.Id == converted.ConvertedEntityId && s.StudentName == lead.FullName);

        // 9. Verify Sale Commission PayrollWorkEntry exists in DB
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;
            var workEntry = await db.PayrollWorkEntries.FirstOrDefaultAsync(w => w.Id == converted.CommissionWorkEntryId!.Value);
            workEntry.Should().NotBeNull();
            workEntry!.EmployeeId.Should().Be(saleEmployee.Id);
            workEntry.WorkType.Should().Be("SALE_COMMISSION");
            workEntry.Amount.Should().Be(325_000m);
            db.BypassTenantFilter = false;
        }

        // 10. Verify CRM Analytics reports accurate conversion & Sale leaderboard
        var analytics = (await admin.GetFromJsonAsync<ApiResponse<CrmAnalyticsDto>>(
            "/api/v1/crm/analytics?businessSegment=TECHNOLOGY_EDUCATION"))!.Data!;
        analytics.WonLeads.Should().BeGreaterThanOrEqualTo(1);
        analytics.ConversionRatePercent.Should().BeGreaterThan(0m);
        analytics.BySource.Should().Contain(s => s.Source == "Facebook" && s.WonLeads >= 1);
        analytics.BySaleEmployee.Should().Contain(s => s.EmployeeId == saleEmployee.Id && s.TotalCommission >= 325_000m);
    }
}
