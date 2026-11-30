using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Infrastructure.Integration.Connectors;
using Microsoft.Extensions.Configuration;

namespace InternalManagement.UnitTests.Integration;

public sealed class CscaCourseLmsPayrollClientTests
{
    [Fact]
    public async Task QueryTeacherCostsAsync_ShouldUseSignedPayrollEndpointAndParseItems()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(request =>
        {
            captured = request;
            var json = """
                {
                  "success": true,
                  "correlationId": "corr-1",
                  "data": {
                    "sourceSystem": "CSCA_COURSE",
                    "calculatedAt": "2026-10-27T01:00:00Z",
                    "includeProjected": true,
                    "items": [{
                      "teacherSourceId": "4f53f5d6632f4dabb649319f66ef7934",
                      "teacherLmsId": 7,
                      "teacherName": "Teacher A",
                      "teacherUsername": "teacher-a",
                      "courseSourceId": "course-1",
                      "courseTitle": "CSCA",
                      "classSourceId": "class-1",
                      "classLmsId": 8,
                      "classTitle": "Class A",
                      "teachingRole": "lead",
                      "sessionSourceId": "session-1",
                      "sessionLmsId": 9,
                      "sessionTitle": "Lesson 1",
                      "startTime": "2026-10-01T01:00:00Z",
                      "endTime": "2026-10-01T03:00:00Z",
                      "status": "ended",
                      "isCompleted": true,
                      "durationHours": 2,
                      "effectiveHourlyRate": 200000,
                      "teacherHourlyRate": 200000,
                      "classHourlyRateOverride": null,
                      "accruedAmount": 400000,
                      "projectedAmount": 400000,
                      "bonusAmount": 50000,
                      "deductionAmount": 0,
                      "paymentStatus": "pending",
                      "paidAt": null,
                      "sourceUpdatedAt": "2026-10-02T01:00:00Z",
                      "actualDurationMinutes": 115,
                      "attendance": {
                        "required": true,
                        "checkInAt": "2026-10-01T01:05:00Z",
                        "checkInStatus": "late",
                        "lateMinutes": 5,
                        "checkOutAt": "2026-10-01T03:00:00Z",
                        "checkOutStatus": "completed",
                        "earlyLeaveMinutes": 0,
                        "payrollEligible": true
                      }
                    }]
                  }
                }
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Integrations:CscaCourseLms:BaseUrl"] = "https://csca.example",
            ["Integrations:CscaCourseLms:ServiceToken"] = "service-token",
            ["Integrations:CscaCourseLms:IntegrationKey"] = "integration-key",
            ["Integrations:CscaCourseLms:HmacSecret"] = "a-secret-long-enough-for-test"
        }).Build();
        var client = new CscaCourseLmsClient(new HttpClient(handler), configuration);

        var result = await client.QueryTeacherCostsAsync(
            new LmsTeacherCostQuery(IncludeProjected: true),
            new LmsOutboundRequestContext("idem-1", "corr-1"),
            CancellationToken.None);

        result.SourceSystem.Should().Be("CSCA_COURSE");
        result.Items.Should().ContainSingle();
        result.Items[0].AccruedAmount.Should().Be(400000);
        result.Items[0].TeacherHourlyRate.Should().Be(200000m);
        result.Items[0].ClassHourlyRateOverride.Should().BeNull();
        result.Items[0].ActualDurationMinutes.Should().Be(115);
        result.Items[0].Attendance.Should().NotBeNull();
        result.Items[0].Attendance!.CheckInStatus.Should().Be("late");
        result.Items[0].Attendance!.LateMinutes.Should().Be(5);
        result.Items[0].Attendance!.PayrollEligible.Should().BeTrue();
        captured.Should().NotBeNull();
        captured!.RequestUri!.AbsolutePath.Should().Be("/api/integrations/v1/payroll/teacher-costs/query");
        captured.Headers.Should().ContainKey("X-Signature");
        captured.Headers.Should().ContainKey("X-Integration-Key");
        captured.Headers.GetValues("Idempotency-Key").Should().ContainSingle("idem-1");
    }

    [Fact]
    public async Task UpdateTeacherSettlementAsync_ShouldUseSignedSettlementEndpointAndSerializeValues()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new StubHandler(async request =>
        {
            captured = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"success\":true}", Encoding.UTF8, "application/json")
            };
        });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Integrations:CscaCourseLms:BaseUrl"] = "https://csca.example",
            ["Integrations:CscaCourseLms:ServiceToken"] = "service-token",
            ["Integrations:CscaCourseLms:IntegrationKey"] = "integration-key",
            ["Integrations:CscaCourseLms:HmacSecret"] = "a-secret-long-enough-for-test"
        }).Build();
        var client = new CscaCourseLmsClient(new HttpClient(handler), configuration);
        var paidAt = new DateTime(2026, 11, 6, 2, 30, 0, DateTimeKind.Utc);

        await client.UpdateTeacherSettlementAsync(
            new LmsTeacherSettlementUpdate(7, 125000, 25000, "processing", "Reviewed", paidAt, "all"),
            new LmsOutboundRequestContext("settlement-1", "corr-settlement-1"),
            CancellationToken.None);

        captured.Should().NotBeNull();
        captured!.RequestUri!.AbsolutePath.Should().Be("/api/integrations/v1/payroll/teacher-settlements/update");
        captured.Headers.Should().ContainKey("X-Signature");
        captured.Headers.Should().ContainKey("X-Integration-Key");
        captured.Headers.GetValues("Idempotency-Key").Should().ContainSingle("settlement-1");
        using var document = JsonDocument.Parse(capturedBody!);
        var root = document.RootElement;
        root.GetProperty("teacherLmsId").GetInt64().Should().Be(7);
        root.GetProperty("bonusAmount").GetDecimal().Should().Be(125000);
        root.GetProperty("deductionAmount").GetDecimal().Should().Be(25000);
        root.GetProperty("paymentStatus").GetString().Should().Be("processing");
        root.GetProperty("notes").GetString().Should().Be("Reviewed");
        root.GetProperty("period").GetString().Should().Be("all");
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request);
    }
}
