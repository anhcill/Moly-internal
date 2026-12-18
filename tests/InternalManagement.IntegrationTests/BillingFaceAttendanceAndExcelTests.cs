using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Saas.DTOs;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InternalManagement.IntegrationTests;

public class BillingFaceAttendanceAndExcelTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public BillingFaceAttendanceAndExcelTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> LoginAdminAsync()
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("admin", "Admin@123456"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.Data!.AccessToken);
        return client;
    }

    private static List<string> ReadExcelSheetNames(byte[] xlsxBytes)
    {
        using var ms = new MemoryStream(xlsxBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var workbookEntry = zip.GetEntry("xl/workbook.xml");
        workbookEntry.Should().NotBeNull("exported file must be a valid OpenXML workbook");
        using var stream = workbookEntry!.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return doc.Descendants(ns + "sheet")
            .Select(e => e.Attribute("name")?.Value ?? string.Empty)
            .ToList();
    }

    [Fact]
    public async Task ConcurrentBillingOverviewAndAdminTenants_NeverReturns409_AndPlatformDefaultsToEnterprise()
    {
        var client1 = await LoginAdminAsync();
        var client2 = await LoginAdminAsync();
        var client3 = await LoginAdminAsync();

        var tasks = new[]
        {
            client1.GetAsync("/api/v1/billing/overview"),
            client2.GetAsync("/api/v1/admin/tenants"),
            client3.GetAsync("/api/v1/billing/overview"),
            client1.GetAsync("/api/v1/company/settings")
        };

        var responses = await Task.WhenAll(tasks);

        foreach (var resp in responses)
        {
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var overview = await responses[0].Content.ReadFromJsonAsync<ApiResponse<BillingOverviewDto>>();
        overview.Should().NotBeNull();
        overview!.Success.Should().BeTrue();
        overview.Data!.Subscription.PlanCode.Should().Be("ENTERPRISE");
        overview.Data.Subscription.Status.Should().Be("Active");
    }

    [Fact]
    public async Task TeacherFaceAttendanceWebhook_ProjectsDailyAttendance_PreservesManualRecord_AndFeedsAccuratePayrollAnd4SheetExcel()
    {
        var admin = await LoginAdminAsync();
        const string webhookSecret = "test-csca-face-webhook-secret-2026";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var existingSource = await db.IntegrationSources
                .FirstOrDefaultAsync(s => s.Code == "CSCA_COURSE_LMS");
            if (existingSource is null)
            {
                var companyId = await db.Companies.Select(c => c.Id).FirstAsync();
                db.IntegrationSources.Add(new IntegrationSource
                {
                    CompanyId = companyId,
                    Code = "CSCA_COURSE_LMS",
                    Name = "CSCA Course LMS Test",
                    BaseUrl = "https://www.molycourse.online",
                    AuthType = "HMAC",
                    CredentialReference = webhookSecret,
                    IsActive = true
                });
            }
            else
            {
                existingSource.CredentialReference = webhookSecret;
                existingSource.IsActive = true;
            }
            await db.SaveChangesAsync();
        }

        async Task<HttpResponseMessage> PostSignedCscaWebhookAsync(string eventId, string eventType, string payloadJson)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
            var sig = $"sha256={Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadJson)))}";
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/webhooks/CSCA_COURSE_LMS")
            {
                Content = JsonContent.Create(new WebhookIngestRequest(eventId, eventType, payloadJson))
            };
            req.Headers.Add("X-Hub-Signature-256", sig);
            var anon = _factory.CreateClient();
            return await anon.SendAsync(req);
        }

        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var teacherCode = $"GVF{tag}";

        // 1. Create a part-time teacher with bank details
        var createEmpRes = await admin.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(
            EmployeeCode: teacherCode,
            FullName: $"Giáo viên FaceID {tag}",
            Email: $"gvf_{tag.ToLowerInvariant()}@moly.edu.vn",
            Phone: "0912345678",
            Position: "Giảng viên CSCA",
            BaseSalary: 0m,
            DepartmentId: null,
            BusinessUnitId: null,
            JoinedDate: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Status: "Active",
            EmploymentType: EmploymentType.PART_TIME,
            PartTimeCalculationMethod: PartTimeCalculationMethod.HOURLY,
            PartTimeUnitRate: 250_000m,
            BankName: "MBBank",
            BankAccountNumber: "0988776655",
            BankAccountHolder: $"GIAO VIEN FACEID {tag}"));
        createEmpRes.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
        var teacher = (await createEmpRes.Content.ReadFromJsonAsync<ApiResponse<EmployeeDto>>())!.Data!;

        // 2. Send a verified FaceID check-in + check-out webhook on 2026-07-10 (19:00–21:00 GMT+7 = 12:00–14:00 UTC)
        var verifiedPayloadJson = JsonSerializer.Serialize(new
        {
            sourceSystem = "CSCA_COURSE_LMS",
            eventType = "lms.teacher_attendance.recorded",
            trigger = "face_check_out",
            occurredAt = "2026-07-10T14:02:00Z",
            teacherLmsId = 910001,
            teacherSourceId = teacher.Id.ToString(),
            teacherCode,
            teacherEmail = teacher.Email,
            teacherUsername = teacherCode.ToLowerInvariant(),
            teacherName = teacher.FullName,
            courseSourceId = "CSCA-MATH",
            courseTitle = "Toán CSCA",
            classLmsId = 7101,
            classSourceId = "CSCA-2026-F1",
            classTitle = "Toán CSCA FaceID",
            sessionLmsId = 810001,
            sessionSourceId = "SESSION-810001",
            sessionTitle = "Buổi 1 · Đạo hàm",
            startTime = "2026-07-10T12:00:00Z",
            endTime = "2026-07-10T14:00:00Z",
            status = "ended",
            isPayable = true,
            durationHours = 2.0m,
            effectiveHourlyRate = 250_000m,
            actualDurationMinutes = 117,
            attendance = new
            {
                required = true,
                faceEnrollmentStatus = "approved",
                checkInAt = "2026-07-10T12:03:00Z",
                checkInStatus = "on_time",
                lateMinutes = 3,
                checkInLivenessScore = 98.4m,
                checkInFaceSimilarity = 99.1m,
                checkInProvider = "aws_rekognition",
                checkOutAt = "2026-07-10T14:00:00Z",
                checkOutStatus = "on_time",
                earlyLeaveMinutes = 0,
                checkOutLivenessScore = 97.9m,
                checkOutFaceSimilarity = 98.8m,
                checkOutProvider = "aws_rekognition",
                payrollEligible = true,
                adminOverrideStatus = (string?)null,
                adminOverrideNote = (string?)null,
                updatedAt = "2026-07-10T14:02:00Z"
            }
        });

        var webhookRes1 = await PostSignedCscaWebhookAsync(
            $"face_evt_ok_{tag}", "lms.teacher_attendance.recorded", verifiedPayloadJson);
        webhookRes1.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // 3. Send a SECOND session on 2026-07-11 that was REJECTED by Admin (must NOT be paid!)
        var rejectedPayloadJson = JsonSerializer.Serialize(new
        {
            sourceSystem = "CSCA_COURSE_LMS",
            eventType = "lms.teacher_attendance.recorded",
            trigger = "admin_override",
            occurredAt = "2026-07-11T14:10:00Z",
            teacherLmsId = 910001,
            teacherSourceId = teacher.Id.ToString(),
            teacherCode,
            teacherEmail = teacher.Email,
            teacherName = teacher.FullName,
            classLmsId = 7101,
            classSourceId = "CSCA-2026-F1",
            classTitle = "Toán CSCA FaceID",
            sessionLmsId = 810002,
            sessionSourceId = "SESSION-810002",
            sessionTitle = "Buổi 2 · Chấm công gian lận",
            startTime = "2026-07-11T12:00:00Z",
            endTime = "2026-07-11T14:00:00Z",
            status = "ended",
            isPayable = true,
            durationHours = 2.0m,
            effectiveHourlyRate = 250_000m,
            actualDurationMinutes = 5,
            attendance = new
            {
                required = true,
                faceEnrollmentStatus = "approved",
                checkInAt = "2026-07-11T12:00:00Z",
                checkInStatus = "on_time",
                lateMinutes = 0,
                checkOutAt = "2026-07-11T12:05:00Z",
                checkOutStatus = "manual_review",
                earlyLeaveMinutes = 115,
                payrollEligible = false,
                adminOverrideStatus = "rejected",
                adminOverrideNote = "Không khớp thời lượng dạy",
                updatedAt = "2026-07-11T14:10:00Z"
            }
        });

        var webhookRes2 = await PostSignedCscaWebhookAsync(
            $"face_evt_rej_{tag}", "lms.teacher_attendance.recorded", rejectedPayloadJson);
        webhookRes2.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // 4. Verify GMT+7 AttendanceRecord was projected cleanly on 2026-07-10 (19:03 - 21:00, 1.95h, CSCA_FACE_ID)
        var attListRes = await admin.GetAsync($"/api/v1/attendance?fromDate=2026-07-10&toDate=2026-07-11&employeeId={teacher.Id}");
        attListRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var attPage = (await attListRes.Content.ReadFromJsonAsync<ApiResponse<PaginatedResult<AttendanceRecordDto>>>())!.Data!;
        var day1 = attPage.Items.Single(a => a.Date == new DateOnly(2026, 7, 10));
        day1.Source.Should().Be("CSCA_FACE_ID");
        day1.CheckInTime.Should().Be(new TimeOnly(19, 3));
        day1.CheckOutTime.Should().Be(new TimeOnly(21, 0));
        day1.WorkHours.Should().Be(1.95m);
        day1.LateMinutes.Should().Be(3);
        day1.FaceConfidenceScore.Should().BeGreaterThan(98m);
        day1.SessionCount.Should().Be(1);

        // 5. Record a MANUAL attendance on 2026-07-12, then send a FaceID webhook on the SAME day -> manual record MUST NOT be overwritten!
        var manualRes = await admin.PostAsJsonAsync("/api/v1/attendance", new CreateAttendanceRecordRequest(
            teacher.Id, new DateOnly(2026, 7, 12), new TimeOnly(8, 0), new TimeOnly(17, 0), 8m, "Present"));
        manualRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var sameDayFaceJson = verifiedPayloadJson
            .Replace("810001", "810003")
            .Replace("2026-07-10", "2026-07-12");
        var webhookRes3 = await PostSignedCscaWebhookAsync(
            $"face_evt_manual_{tag}", "lms.teacher_attendance.recorded", sameDayFaceJson);
        webhookRes3.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var day3Res = await admin.GetFromJsonAsync<ApiResponse<PaginatedResult<AttendanceRecordDto>>>(
            $"/api/v1/attendance?fromDate=2026-07-12&toDate=2026-07-12&employeeId={teacher.Id}");
        var day3 = day3Res!.Data!.Items.Single();
        day3.Source.Should().Be("Manual");
        day3.WorkHours.Should().Be(8m);

        // 6. Export Attendance Excel (.xlsx)
        var attExportRes = await admin.GetAsync($"/api/v1/attendance/export?fromDate=2026-07-01&toDate=2026-07-31&employeeId={teacher.Id}");
        attExportRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var attExportBytes = await attExportRes.Content.ReadAsByteArrayAsync();
        ReadExcelSheetNames(attExportBytes).Should().Contain("Chấm công chi tiết");

        // 7. Create Payroll Period for July 2026, seed full-time attendance, calculate, and export 4-sheet Payroll Excel
        var periodRes = await admin.PostAsJsonAsync("/api/v1/payroll/periods", new CreatePayrollPeriodRequest(
            $"Kỳ lương FaceID {tag}", new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)));
        periodRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var periodId = (await periodRes.Content.ReadFromJsonAsync<ApiResponse<PayrollPeriodDto>>())!.Data!.Id;

        var empListRes = await admin.GetFromJsonAsync<ApiResponse<PaginatedResult<EmployeeDto>>>("/api/v1/employees?pageSize=100");
        foreach (var emp in empListRes!.Data!.Items.Where(e => e.Status == "Active" && e.EmploymentType == EmploymentType.FULL_TIME))
        {
            var seedRes = await admin.PostAsJsonAsync("/api/v1/attendance",
                new CreateAttendanceRecordRequest(emp.Id, new DateOnly(2026, 7, 1), new TimeOnly(8, 0), new TimeOnly(17, 0), 8m, "Present"));
            seedRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var calcRes = await admin.PostAsync($"/api/v1/payroll/periods/{periodId}/calculate", null);
        var calcBody = await calcRes.Content.ReadAsStringAsync();
        calcRes.StatusCode.Should().Be(HttpStatusCode.OK, calcBody);

        var payslipsRes = await admin.GetFromJsonAsync<ApiResponse<PaginatedResult<PayslipDto>>>($"/api/v1/payroll/periods/{periodId}/payslips?pageSize=100");
        var teacherSlip = payslipsRes!.Data!.Items.FirstOrDefault(p => p.EmployeeId == teacher.Id);
        teacherSlip.Should().NotBeNull("part-time teacher with verified FaceID session must receive a payslip");
        teacherSlip!.GrossSalary.Should().BeGreaterThan(0m);

        var excelRes = await admin.GetAsync($"/api/v1/payroll-exports/periods/{periodId}/xlsx");
        excelRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var excelBytes = await excelRes.Content.ReadAsByteArrayAsync();
        var sheets = ReadExcelSheetNames(excelBytes);
        sheets.Should().Equal("Bảng lương", "Chấm công khuôn mặt", "Chi tiết buổi dạy LMS", "Điều chỉnh & Đầu việc");
    }
}
