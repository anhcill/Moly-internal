using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class FinanceWorkspaceClientTests
{
    [Fact]
    public async Task TuitionReview_UsesSameEducationUnitAsReceivables()
    {
        var unit = Guid.NewGuid();
        var sample = EducationReviewTests.TuitionSample();
        using var http = new HttpClient(new Handler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/v1/finance/workspace/tuition-review", request.RequestUri!.AbsolutePath);
            Assert.Equal(unit.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
            return Task.FromResult(Json(JsonSerializer.Serialize(new ApiClient.ApiEnvelope<ApiClient.TuitionReview>(true, sample, null))));
        })) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        api.RestoreSession(Session(unit));
        var review = await api.GetTuitionReviewAsync();
        Assert.Equal(sample.Enrollments.First().Balance.StudentId, review!.Enrollments.First().Balance.StudentId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReceivableUpdate_SendsDueDateAndCancellationToPutEndpoint(bool cancelled)
    {
        var receivableId = Guid.NewGuid();
        var cscaBusinessUnitId = Guid.NewGuid();
        var dueDate = new DateTimeOffset(2026, 10, 30, 23, 59, 59, TimeSpan.FromHours(7)).AddTicks(9_999_999).UtcDateTime;
        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal($"/api/v1/finance/workspace/receivables/{receivableId}", request.RequestUri!.AbsolutePath);
            Assert.Equal(cscaBusinessUnitId.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(dueDate, json.RootElement.GetProperty("dueDate").GetDateTime());
            Assert.Equal(cancelled, json.RootElement.GetProperty("cancelled").GetBoolean());
            return Json("{\"success\":true}");
        })) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        api.RestoreSession(Session(cscaBusinessUnitId));
        Assert.True(await api.UpdateStudentReceivableAsync(receivableId, dueDate, cancelled));
    }

    [Fact]
    public void ReceivableAlerts_UseNetPaidAndOutstandingDebt()
    {
        var row = new ApiClient.FinanceReceivableItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Student", "Class", 100, 130, 10, 0, DateTime.UtcNow.AddDays(-1), "Open", "Đã thu đủ");
        // PaidAmount already includes the refund. The API returns 130 net against 100 due.
        Assert.Equal(30, row.OverpaidAmount);
        Assert.Equal(30, (row with { RefundedAmount = 0 }).OverpaidAmount);
        Assert.StartsWith("Thu thừa", row.CollectionAlert);
        Assert.Equal("Quá hạn", (row with { PaidAmount = 10, RefundedAmount = 0, OutstandingAmount = 90 }).CollectionAlert);
        Assert.Empty((row with { Status = "Cancelled" }).CollectionAlert);
    }

    [Fact]
    public async Task Report_UsesInvariantScenarioQueryAndReadsSplitFacts()
    {
        var cscaBusinessUnitId = Guid.NewGuid();
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            using var http = new HttpClient(new Handler((request, _) =>
            {
                Assert.Equal(cscaBusinessUnitId.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
                Assert.Contains("from=2026-10-01", request.RequestUri!.Query);
                Assert.Contains("costFactor=1.25", request.RequestUri.Query);
                return Task.FromResult(Json("""
                    {"success":true,"data":{"from":"2026-09-30T17:00:00Z","to":"2027-03-31T17:00:00Z","currentCash":42,"studentDebt":20,"teacherPayable":10,"forecastClosingCash":22,"months":[{"month":"2026-10-01T00:00:00Z","kind":"Mixed","openingCash":50,"totalInflow":20,"totalOutflow":48,"studentCollections":10,"teacherPayments":12,"plannedIncome":10,"plannedExpense":36,"closingCash":22,"actualInflow":4,"actualOutflow":12,"forecastInflow":16,"forecastOutflow":36}],"receivables":[],"teacherCosts":[],"plannedMovements":[],"cashMovements":[],"asOf":"2026-10-28T00:00:00Z","currentCashIsReconciled":false,"warnings":["Chưa đối soát"]}}
                    """));
            })) { BaseAddress = new Uri("http://localhost/") };
            using var api = new ApiClient(http);
            api.RestoreSession(Session(cscaBusinessUnitId));
            var report = await api.GetFinanceWorkspaceAsync(new DateTime(2026, 10, 1), costFactor: 1.25m);
            Assert.NotNull(report);
            Assert.Equal(16, Assert.Single(report.Months).ForecastInflow);
            Assert.Equal("Thực tế + dự báo", report.Months[0].KindLabel);
            Assert.Single(report.Warnings);
            Assert.False(report.CurrentCashIsReconciled);
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    [Fact]
    public async Task TeacherPayment_SendsCashAndAdvanceCreditWithStableKey()
    {
        var employeeId = Guid.NewGuid();
        var cscaBusinessUnitId = Guid.NewGuid();
        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            Assert.Equal("/api/v1/finance/workspace/teacher-payments", request.RequestUri!.AbsolutePath);
            Assert.Equal(cscaBusinessUnitId.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(employeeId, json.RootElement.GetProperty("employeeId").GetGuid());
            Assert.Equal(0, json.RootElement.GetProperty("amount").GetDecimal());
            Assert.Equal(200, json.RootElement.GetProperty("applyAdvanceAmount").GetDecimal());
            Assert.Equal("retry-key", json.RootElement.GetProperty("idempotencyKey").GetString());
            return Json("{\"success\":true,\"data\":{\"employeeId\":\"" + employeeId + "\",\"teacherName\":\"Cô Lan\",\"settledAmount\":200,\"remainingToPay\":0}}");
        })) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        api.RestoreSession(Session(cscaBusinessUnitId));
        var paid = await api.PayTeacherAsync(employeeId, 0, DateTime.UtcNow, "Cấn trừ", "retry-key", 200);
        Assert.NotNull(paid);
        Assert.Equal(employeeId, paid!.EmployeeId);
        Assert.Equal(200, paid.SettledAmount);
    }

    [Fact]
    public async Task Report_RetainsCscaScopeWhenRefreshingAndRetrying()
    {
        var cscaBusinessUnitId = Guid.NewGuid();
        var financeRequests = 0;
        using var http = new HttpClient(new Handler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/refresh-token", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(JsonSerializer.Serialize(new ApiClient.ApiEnvelope<ApiClient.LoginResponse>(
                    true, Session(cscaBusinessUnitId, "new-access", "new-refresh"), null))));
            }

            Assert.Equal(cscaBusinessUnitId.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
            return Task.FromResult(Interlocked.Increment(ref financeRequests) == 1
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : Json("{\"success\":true,\"data\":null}"));
        })) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        api.RestoreSession(Session(cscaBusinessUnitId));

        Assert.Null(await api.GetFinanceWorkspaceAsync(new DateTime(2026, 10, 1)));
        Assert.Equal(2, financeRequests);
    }

    [Fact]
    public async Task FailedPlan_ReportsBackendValidationAndSendsRecurrenceCount()
    {
        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            Assert.Equal("/api/v1/finance/workspace/planned-movements", request.RequestUri!.AbsolutePath);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(6, json.RootElement.GetProperty("recurrenceCount").GetInt32());
            Assert.Equal("Expense", json.RootElement.GetProperty("transactionType").GetString());
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"success\":false,\"message\":\"Kỳ kế hoạch không hợp lệ\"}", Encoding.UTF8, "application/json") };
        })) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => api.CreateFinancePlanAsync(DateTime.UtcNow, "Expense", "Rent", 100, "Monthly", null, "key", 6));
        Assert.Contains("Kỳ kế hoạch không hợp lệ", error.Message);
    }

    [Fact]
    public async Task TeacherPayroll_CreateAndDeleteEndpoints_SendExpectedPayloads()
    {
        var employeeId = Guid.NewGuid();
        var cscaBusinessUnitId = Guid.NewGuid();
        var calls = new List<(HttpMethod Method, string PathAndQuery)>();

        using var http = new HttpClient(new Handler(async (request, ct) =>
        {
            Assert.Equal(cscaBusinessUnitId.ToString("D"), request.Headers.GetValues("X-Business-Unit-ID").Single());
            calls.Add((request.Method, request.RequestUri!.PathAndQuery));

            if (request.Method == HttpMethod.Post)
            {
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal(employeeId, json.RootElement.GetProperty("employeeId").GetGuid());
                Assert.Equal(250_000m, json.RootElement.GetProperty("teacherHourlyRate").GetDecimal());
                Assert.Equal(1, json.RootElement.GetProperty("initialSessions").GetArrayLength());
                return Json("{\"success\":true,\"data\":{\"teacher\":{\"employeeId\":\"" + employeeId + "\",\"teacherName\":\"Cô Mai\",\"earnedAmount\":500000,\"projectedAmount\":0,\"settledAmount\":0,\"advancesIssued\":0,\"advancesReturned\":0,\"remainingAdvance\":0,\"unpaidEarned\":500000,\"hasManualSessions\":true,\"hasLmsSessions\":false},\"syncedToLms\":false,\"lmsSyncWarning\":null}}");
            }

            if (request.Method == HttpMethod.Delete)
            {
                return Json("{\"success\":true,\"data\":{\"employeeId\":\"" + employeeId + "\",\"teacherName\":\"Cô Mai\",\"removedManualSessions\":1,\"removedPayrollSheet\":true,\"message\":\"Đã xóa thành công\"}}");
            }

            throw new InvalidOperationException("Unexpected HTTP call");
        })) { BaseAddress = new Uri("http://localhost/") };

        using var api = new ApiClient(http);
        api.RestoreSession(Session(cscaBusinessUnitId));

        var created = await api.CreateTeacherPayrollAsync(new ApiClient.CreateTeacherPayrollPayload(
            EmployeeId: employeeId,
            TeacherHourlyRate: 250_000m,
            InitialSessions:
            [
                new ApiClient.AddTeacherManualSessionPayload(
                    0, "Toán 12", null, "Buổi 1", "lead",
                    new DateTime(2026, 8, 3, 13, 0, 0, DateTimeKind.Utc),
                    new DateTime(2026, 8, 3, 15, 0, 0, DateTimeKind.Utc),
                    2m, 250_000m)
            ]));
        Assert.NotNull(created);
        Assert.True(created!.Teacher.IsManualOnly);
        Assert.Equal("Thủ công", created.Teacher.SourceTagDisplay);

        var deletedManualOnly = await api.DeleteTeacherPayrollAsync(employeeId, manualOnly: true);
        Assert.NotNull(deletedManualOnly);
        Assert.Equal(1, deletedManualOnly!.RemovedManualSessions);

        var deletedFull = await api.DeleteTeacherPayrollAsync(employeeId, manualOnly: false);
        Assert.NotNull(deletedFull);
        Assert.True(deletedFull!.RemovedPayrollSheet);

        Assert.Equal((HttpMethod.Post, "/api/v1/finance/workspace/teacher-payroll"), calls[0]);
        Assert.Equal((HttpMethod.Delete, $"/api/v1/finance/workspace/teacher-payroll/{employeeId:D}?manualOnly=true"), calls[1]);
        Assert.Equal((HttpMethod.Delete, $"/api/v1/finance/workspace/teacher-payroll/{employeeId:D}"), calls[2]);
    }

    [Fact]
    public void TeacherSessionGenerator_GeneratesWeeklyBatchDateRangeDuplicateTitlesAndCandidates()
    {
        // Count mode: Mon/Wed/Fri starting Mon 2026-08-03 -> 6 sessions
        var batch = TeacherSessionGenerator.Generate(new TeacherSessionBatchSpec(
            ClassLmsId: 0,
            ClassTitle: "CSCA Lý K2",
            CourseTitle: null,
            SessionTitlePrefix: "Buổi",
            StartIndex: 1,
            TeachingRole: "lead",
            StartDate: new DateTime(2026, 8, 3),
            EndDate: null,
            SessionCount: 6,
            UseDateRange: false,
            Weekdays: [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday],
            StartTimeOfDay: new TimeSpan(20, 0, 0),
            DurationHours: 2m,
            HourlyRate: 250_000m,
            PayableMode: GeneratedSessionPayableMode.AllPayable));

        Assert.Equal(6, batch.Count);
        Assert.Equal(new[] { 3, 5, 7, 10, 12, 14 }, batch.Select(x => x.LocalStart.Day).ToArray());
        Assert.Equal("Buổi 1", batch[0].SessionTitle);
        Assert.Equal("Buổi 6", batch[5].SessionTitle);
        Assert.Equal(new DateTime(2026, 8, 3, 13, 0, 0, DateTimeKind.Utc), batch[0].ToAddPayload().StartTimeUtc);
        Assert.All(batch, s => Assert.Equal(500_000m, s.EstimatedAmount));

        // Date range mode with PastAndTodayOnly
        var range = TeacherSessionGenerator.Generate(
            new TeacherSessionBatchSpec(
                ClassLmsId: 0,
                ClassTitle: "CSCA Lý K2",
                CourseTitle: null,
                SessionTitlePrefix: "Buổi",
                StartIndex: 1,
                TeachingRole: "lead",
                StartDate: new DateTime(2026, 8, 3),
                EndDate: new DateTime(2026, 8, 14),
                SessionCount: 0,
                UseDateRange: true,
                Weekdays: [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday],
                StartTimeOfDay: new TimeSpan(19, 30, 0),
                DurationHours: 2m,
                HourlyRate: 200_000m,
                PayableMode: GeneratedSessionPayableMode.PastAndTodayOnly),
            todayLocalOverride: new DateTime(2026, 8, 8));

        Assert.Equal(6, range.Count);
        Assert.Equal(3, range.Count(x => x.IsPayable));
        Assert.Equal(3, range.Count(x => !x.IsPayable));

        // Smart duplicate title increment
        Assert.Equal("Buổi 6", TeacherSessionGenerator.SuggestNextDuplicateTitle("Buổi 5"));
        Assert.Equal("Luyện đề 13", TeacherSessionGenerator.SuggestNextDuplicateTitle("Luyện đề 12"));
        Assert.Equal("Dạy bù (Bổ sung)", TeacherSessionGenerator.SuggestNextDuplicateTitle("Dạy bù"));

        // Candidate prioritization: no-payroll teachers first, then non-teachers, then existing payroll teachers
        var idExisting = Guid.NewGuid();
        var idNewTeacher = Guid.NewGuid();
        var idNewStaff = Guid.NewGuid();
        var companyId = Guid.NewGuid();
        var candidates = TeacherSessionGenerator.BuildCandidates(
            employees:
            [
                new ApiClient.EmployeeItem(idExisting, companyId, null, null, null, null, null, null, "GV01", "Nguyễn Đã Có", "a@m.vn", null, "Giáo viên", 0, null, "WORKING", DateTime.UtcNow, EmploymentType: 1, PartTimeUnitRate: 220_000m),
                new ApiClient.EmployeeItem(idNewStaff, companyId, null, null, null, null, null, null, "NV02", "Trần Kế Toán", "b@m.vn", null, "Kế toán", 10_000_000m, null, "WORKING", DateTime.UtcNow, EmploymentType: 0, PartTimeUnitRate: null),
                new ApiClient.EmployeeItem(idNewTeacher, companyId, null, null, null, null, null, null, "GV03", "Lê Giáo Viên Mới", "c@m.vn", null, "Giảng viên", 0, null, "WORKING", DateTime.UtcNow, EmploymentType: 1, PartTimeUnitRate: 280_000m)
            ],
            existingTeachers:
            [
                new ApiClient.FinanceTeacherCostItem(idExisting, "Nguyễn Đã Có", 1_000_000m, 0, 0, 0, 0, 0, 1_000_000m)
            ]);

        Assert.Equal(idNewTeacher, candidates[0].EmployeeId);
        Assert.False(candidates[0].HasExistingPayroll);
        Assert.Equal(280_000m, candidates[0].SuggestedHourlyRate);
        Assert.Equal(idNewStaff, candidates[1].EmployeeId);
        Assert.Equal(idExisting, candidates[2].EmployeeId);
        Assert.True(candidates[2].HasExistingPayroll);
    }

    [Fact]
    public async Task SePayStatusSyncAndOutgoingRefresh_UseExpectedEndpointsAndParseResponses()
    {
        var cscaBusinessUnitId = Guid.NewGuid();
        var calls = new List<(HttpMethod Method, string PathAndQuery)>();

        using var http = new HttpClient(new Handler((request, _) =>
        {
            calls.Add((request.Method, request.RequestUri!.PathAndQuery));

            if (request.RequestUri.AbsolutePath == "/api/v1/bank-reconciliation/sepay-status")
            {
                return Task.FromResult(Json("""
                    {"success":true,"data":{"webhookConfigured":true,"userApiConfigured":true,"webhookEndpointPath":"/api/v1/integrations/sepay/webhook","connectedBankCount":1,"connectedBanks":[{"id":"1","bankBrandName":"MBBank","accountNumber":"99990001","accountHolderName":"MOLY","accumulated":5000000,"active":true}],"storedTransactionCount":12,"lastTransactionReceivedAtUtc":"2026-12-23T12:00:00Z","summaryMessage":"✓ Webhook sẵn sàng · ✓ SePay API sẵn sàng"}}
                    """));
            }

            if (request.RequestUri.AbsolutePath == "/api/v1/bank-reconciliation/sync-sepay")
            {
                return Task.FromResult(Json("""
                    {"success":true,"data":{"fetchedCount":5,"insertedCount":2,"skippedCount":3,"connectedBankCount":1,"message":"Đã đồng bộ +2 giao dịch mới"}}
                    """));
            }

            if (request.RequestUri.AbsolutePath == "/api/v1/finance/workspace/sepay-outgoing-match")
            {
                return Task.FromResult(Json("""
                    {"success":true,"data":{"webhookConfigured":true,"matched":true,"transaction":{"sePayId":42,"gateway":"MBBank","accountNumber":"99990001","referenceCode":"FT123","transferAmount":500000,"content":"LUONG MOLYPAY123456","code":"MOLYPAY123456","transactionDateUtc":"2026-12-23T12:00:00Z","receivedAtUtc":"2026-12-23T12:00:02Z"}}}
                    """));
            }

            throw new InvalidOperationException("Unexpected call: " + request.RequestUri);
        })) { BaseAddress = new Uri("http://localhost/") };

        using var api = new ApiClient(http);
        api.RestoreSession(Session(cscaBusinessUnitId));

        var status = await api.GetSePayStatusAsync();
        Assert.NotNull(status);
        Assert.True(status!.WebhookConfigured);
        Assert.True(status.UserApiConfigured);
        Assert.Single(status.ConnectedBanks);

        var synced = await api.SyncSePayTransactionsAsync(50);
        Assert.NotNull(synced);
        Assert.Equal(2, synced!.InsertedCount);

        var outgoing = await api.CheckSePayOutgoingMatchAsync("MOLYPAY123456", 500_000m, refreshFromApi: true);
        Assert.NotNull(outgoing);
        Assert.True(outgoing!.Matched);
        Assert.Equal("FT123", outgoing.Transaction!.ReferenceCode);

        Assert.Equal((HttpMethod.Get, "/api/v1/bank-reconciliation/sepay-status"), calls[0]);
        Assert.Equal((HttpMethod.Post, "/api/v1/bank-reconciliation/sync-sepay?limit=50"), calls[1]);
        Assert.Equal((HttpMethod.Get, "/api/v1/finance/workspace/sepay-outgoing-match?trackingCode=MOLYPAY123456&expectedAmount=500000&refreshFromApi=true"), calls[2]);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static ApiClient.LoginResponse Session(Guid cscaBusinessUnitId, string accessToken = "access", string refreshToken = "refresh") =>
        new(accessToken, refreshToken, DateTime.UtcNow.AddHours(1),
            new ApiClient.UserInfo(Guid.NewGuid(), "admin", "admin@example.test", "Admin", [], [],
                AccessibleBusinessUnits: [new ApiClient.BusinessUnitItem(cscaBusinessUnitId, "CSCA", "CSCA")]));

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }
}
