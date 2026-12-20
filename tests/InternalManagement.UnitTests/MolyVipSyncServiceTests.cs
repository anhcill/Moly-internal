using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;
using Xunit;

namespace InternalManagement.UnitTests;

public sealed class MolyVipSyncServiceTests
{
    [Theory]
    [InlineData("Toán CSCA - Lớp 01", "Khóa học csca tháng 10", "CSCA-2026-01", "MATH")]
    [InlineData("Vật Lý CSCA- Lớp 02", "Khóa học csca tháng 10", "CSCA-2026-02", "PHYSICS")]
    [InlineData("Tiếng trung xã hội tháng 01/2027", "Khóa học csca tháng 10", "CSCA-2026-13", "CHINESE_SOC")]
    [InlineData("Tiếng trung tự nhiên K01", "Khóa học csca tháng 10", "CSCA-2026-14", "CHINESE_SCI")]
    [InlineData("Hóa học cấp tốc", "Khóa học csca tháng 10", "CSCA-2026-15", "CHEMISTRY")]
    [InlineData("Khóa record tiếng trung xã hội", "Khóa học record TTXH", "CSCA-2026-09", "CHINESE_SOC")]
    [InlineData("Lớp Vật lý thầy Toàn", "Khóa học CSCA", "CSCA-2026-16", "PHYSICS")]
    [InlineData("Văn hóa Trung Quốc", "Khóa bổ trợ", "CSCA-2026-17", null)]
    [InlineData("Combo Toán - Lý - Hóa", "Khóa học tổng hợp", "CSCA-2026-18", null)]
    [InlineData("01", "Khóa học csca tháng 10", "01", null)]
    public void InferSubjectCode_MatchesProductionClassNames(string className, string courseTitle, string code, string? expected)
    {
        MolySubjectClassifier.InferSubjectCode(className, courseTitle, code).Should().Be(expected);
    }

    [Fact]
    public void IsTrialEffective_DetectsFlagZeroFeeAndTrialName()
    {
        MolySubjectClassifier.IsTrialEffective(true, 1_000_000m, "Toán CSCA").Should().BeTrue();
        MolySubjectClassifier.IsTrialEffective(false, 0m, "Toán CSCA").Should().BeTrue();
        MolySubjectClassifier.IsTrialEffective(false, 500_000m, "Lớp học thử toán CSCA").Should().BeTrue();
        MolySubjectClassifier.IsTrialEffective(false, 2_000_000m, "Toán CSCA - Lớp 01").Should().BeFalse();
    }

    [Fact]
    public void EvaluateClassLifecycle_DetectsEndedEndingSoonAndActive()
    {
        var now = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

        MolySubjectClassifier.EvaluateClassLifecycle("Active", now.AddDays(-2), now).LifecycleStatus.Should().Be("Ended");
        MolySubjectClassifier.EvaluateClassLifecycle("Completed", now.AddDays(30), now).LifecycleStatus.Should().Be("Ended");
        MolySubjectClassifier.EvaluateClassLifecycle("Active", now.AddDays(7), now).LifecycleStatus.Should().Be("EndingSoon");
        MolySubjectClassifier.EvaluateClassLifecycle("Active", now.AddDays(45), now).LifecycleStatus.Should().Be("Active");
        MolySubjectClassifier.EvaluateClassLifecycle("Active", null, now).LifecycleStatus.Should().Be("NoEndDate");
    }

    [Fact]
    public async Task GetLiveStudentsWorkspace_GroupsMultiSubjectStudentsAndComputesMissingSubjects()
    {
        await using var db = CreateDb();
        var companyId = SeedClassesAndStudents(db, out var mathClassId, out var physicsClassId, out _);

        var fakeClient = new FakeMolyStudioVipClient
        {
            LookupData =
            [
                new MolyStudioLookupUser(
                    "multi@student.vn", "multi@student.vn", true, 10, "Nguyễn Đa Môn",
                    IsActiveVip: true, IsExpiredVip: false, SubscriptionTier: "vip",
                    VipExpiresAt: DateTime.UtcNow.AddDays(40),
                    AllowedSubjects: ["MATH"],
                    PendingGrants: []),
                new MolyStudioLookupUser(
                    "new@student.vn", "new@student.vn", false, null, null,
                    IsActiveVip: false, IsExpiredVip: false, SubscriptionTier: "basic",
                    VipExpiresAt: null,
                    AllowedSubjects: [],
                    PendingGrants: [])
            ]
        };

        var service = new MolyVipSyncService(db, new StubCurrentUser(companyId), fakeClient, NullLogger<MolyVipSyncService>.Instance);

        var workspace = await service.GetLiveStudentsWorkspaceAsync(new MolyVipLiveStudentsQuery());

        workspace.Connected.Should().BeTrue();
        // Trial student is excluded by default
        workspace.Students.Should().HaveCount(2);

        var multi = workspace.Students.Single(s => s.Email == "multi@student.vn");
        multi.RequiredSubjects.Should().BeEquivalentTo(["MATH", "PHYSICS"]);
        multi.MolyCurrentSubjects.Should().BeEquivalentTo(["MATH"]);
        multi.MissingSubjects.Should().BeEquivalentTo(["PHYSICS"]);
        multi.SyncStatus.Should().Be("MissingSubjects");

        var pendingCandidate = workspace.Students.Single(s => s.Email == "new@student.vn");
        pendingCandidate.RequiredSubjects.Should().BeEquivalentTo(["PHYSICS"]);
        pendingCandidate.MissingSubjects.Should().BeEquivalentTo(["PHYSICS"]);
        pendingCandidate.SyncStatus.Should().Be("NeedsPending");

        // Approve entire Physics class manually: grants ONLY missing PHYSICS to multi@student.vn and creates Pending for new@student.vn
        var grantResult = await service.GrantVipAsync(new GrantMolyVipRequest
        {
            ApproveClassId = physicsClassId,
            SubjectMode = "MissingOnly",
            DurationDays = 90,
            AllowPending = true,
            SendEmail = true,
            Reason = "Duyệt lớp Vật Lý"
        });

        grantResult.Succeeded.Should().BeTrue();
        grantResult.Value!.GrantedCount.Should().Be(1);
        grantResult.Value!.PendingCount.Should().Be(1);
        fakeClient.LastGrantBatch.Should().HaveCount(2);
        fakeClient.LastGrantBatch.Single(i => i.Email == "multi@student.vn").AllowedSubjects.Should().BeEquivalentTo(["PHYSICS"]);
        fakeClient.LastGrantBatch.Single(i => i.Email == "new@student.vn").AllowedSubjects.Should().BeEquivalentTo(["PHYSICS"]);

        var logs = await db.MolyVipGrantLogs.AsNoTracking().ToListAsync();
        logs.Should().HaveCount(2);
        logs.Select(l => l.Mode).Should().BeEquivalentTo(["GrantedImmediate", "PendingCreated"]);
    }

    [Fact]
    public async Task GetLiveStudentsWorkspace_ReturnsCscaClassesWhenCurrentUserBelongsToHqBusinessUnit()
    {
        await using var db = CreateDb();
        var companyId = SeedClassesAndStudents(db, out _, out _, out _);

        var hqBu = new BusinessUnit { CompanyId = companyId, Code = "HQ", Name = "Headquarter" };
        var cscaBu = new BusinessUnit { CompanyId = companyId, Code = "CSCA", Name = "CSCA Academy" };
        db.BusinessUnits.AddRange(hqBu, cscaBu);
        foreach (var cls in await db.CscaClasses.ToListAsync())
            cls.BusinessUnitId = cscaBu.Id;
        await db.SaveChangesAsync();

        var service = new MolyVipSyncService(
            db,
            new StubCurrentUser(companyId, hqBu.Id),
            new FakeMolyStudioVipClient(),
            NullLogger<MolyVipSyncService>.Instance);

        var workspace = await service.GetLiveStudentsWorkspaceAsync(new MolyVipLiveStudentsQuery());

        workspace.Connected.Should().BeTrue();
        workspace.Classes.Should().HaveCount(2);
        workspace.Students.Should().HaveCount(2);
    }

    [Fact]
    public async Task MolyClients_StripUtf8BomAndWhitespaceFromIntegrationKeyHeader()
    {
        var capturedKeys = new List<string>();
        using var handler = new CaptureHeaderHandler(capturedKeys);
        using var httpClient = new HttpClient(handler, disposeHandler: false);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Integrations:CscaMoliStudio:BaseUrl"] = "https://example.test",
                ["Integrations:CscaMoliStudio:IntegrationKey"] = "\uFEFF  test-ascii-key-123  \r\n"
            })
            .Build();

        var vipClient = new MolyStudioVipClient(httpClient, config, NullLogger<MolyStudioVipClient>.Instance);
        var catalog = await vipClient.GetCatalogAsync();

        catalog.Connected.Should().BeTrue();
        capturedKeys.Should().ContainSingle().Which.Should().Be("test-ascii-key-123");

        using var onlineHttpClient = new HttpClient(handler, disposeHandler: false);
        var onlineService = new CscaOnlineService(onlineHttpClient, config, NullLogger<CscaOnlineService>.Instance);
        var materials = await onlineService.GetMaterialsAsync(null, 10, CancellationToken.None);

        materials.Should().BeEmpty();
        capturedKeys.Should().HaveCount(2);
        capturedKeys[1].Should().Be("test-ascii-key-123");
    }

    [Fact]
    public async Task ExpiredPremiumUser_IsMarkedExpired_AndExternalEmailGrantOrRevokeIsRejected()
    {
        await using var db = CreateDb();
        var companyId = SeedClassesAndStudents(db, out _, out _, out _);

        var fakeClient = new FakeMolyStudioVipClient
        {
            LookupData =
            [
                new MolyStudioLookupUser(
                    "multi@student.vn", "multi@student.vn", true, 10, "Nguyễn Đa Môn",
                    IsActiveVip: false, IsExpiredVip: true, SubscriptionTier: "premium",
                    VipExpiresAt: DateTime.UtcNow.AddDays(-5),
                    AllowedSubjects: ["*"],
                    PendingGrants: [])
            ]
        };

        var service = new MolyVipSyncService(db, new StubCurrentUser(companyId), fakeClient, NullLogger<MolyVipSyncService>.Instance);
        var workspace = await service.GetLiveStudentsWorkspaceAsync(new MolyVipLiveStudentsQuery());

        var expiredPrem = workspace.Students.Single(s => s.Email == "multi@student.vn");
        expiredPrem.SyncStatus.Should().Be("Expired");
        expiredPrem.MissingSubjects.Should().BeEquivalentTo(["MATH", "PHYSICS"]);

        // External email NOT belonging to company must be rejected on Grant and Revoke
        var grantExternal = await service.GrantVipAsync(new GrantMolyVipRequest
        {
            Targets = [new GrantMolyVipTargetRequest("outsider@stranger.com", "Stranger")],
            Tier = "premium",
            DurationDays = 365
        });
        grantExternal.Succeeded.Should().BeTrue();
        grantExternal.Value!.FailedCount.Should().Be(1);
        grantExternal.Value!.GrantedCount.Should().Be(0);
        fakeClient.LastGrantBatch.Should().BeEmpty();

        var revokeExternal = await service.RevokeVipAsync(new RevokeMolyVipRequest("outsider@stranger.com"));
        revokeExternal.Succeeded.Should().BeFalse();

        // Legitimate company student revoke passes revokeAllSources = false (preserves direct web purchases)
        var revokeOwn = await service.RevokeVipAsync(new RevokeMolyVipRequest("multi@student.vn", CancelPending: true, Reason: "Hoàn học phí"));
        revokeOwn.Succeeded.Should().BeTrue();
        fakeClient.LastRevokeAllSources.Should().BeFalse();
    }

    private sealed class CaptureHeaderHandler(List<string> capturedKeys) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.TryGetValues("X-Integration-Key", out var values))
            {
                var key = values.First();
                key.All(char.IsAscii).Should().BeTrue();
                capturedKeys.Add(key);
            }

            var json = request.RequestUri!.AbsolutePath.Contains("catalog", StringComparison.OrdinalIgnoreCase)
                ? """{"success":true,"data":{"subjects":[],"packages":[]}}"""
                : """{"data":[]}""";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task GrantVipAsync_PropagatesEmailSentAndEmailWarningToResultAndAuditLog()
    {
        using var db = CreateDb();
        var companyId = SeedClassesAndStudents(db, out _, out _, out _);

        var fakeClient = new FakeMolyStudioVipClient
        {
            LookupData =
            [
                new("multi@student.vn", "multi@student.vn", true, 10, "Nguyễn Đa Môn", false, false, "basic", null, [], [])
            ],
            EmailWarningsByEmail = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["new@student.vn"] = "Email bị bỏ qua do địa chỉ nằm trong danh sách chặn (hard bounce / spam complaint)."
            }
        };
        var sut = new MolyVipSyncService(db, new StubCurrentUser(companyId), fakeClient, NullLogger<MolyVipSyncService>.Instance);

        var res = await sut.GrantVipAsync(new GrantMolyVipRequest
        {
            Targets = [new("multi@student.vn"), new("new@student.vn")],
            AllowPending = true,
            SendEmail = true
        });

        Assert.True(res.Succeeded);
        Assert.NotNull(res.Value);
        Assert.Equal(1, res.Value!.GrantedCount);
        Assert.Equal(1, res.Value.PendingCount);
        Assert.Equal(1, res.Value.EmailSentCount);
        Assert.Equal(1, res.Value.EmailFailedCount);

        var okItem = Assert.Single(res.Value.Results, r => r.Email == "multi@student.vn");
        Assert.True(okItem.EmailSent);
        Assert.Null(okItem.EmailWarning);

        var warnItem = Assert.Single(res.Value.Results, r => r.Email == "new@student.vn");
        Assert.False(warnItem.EmailSent);
        Assert.Contains("danh sách chặn", warnItem.EmailWarning);

        var history = await sut.GetGrantHistoryAsync(null);
        var warnLog = Assert.Single(history, h => h.StudentEmail == "new@student.vn");
        Assert.StartsWith("[Cảnh báo email]", warnLog.ErrorMessage);
    }

    private static ApplicationDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"MolyVipTests_{Guid.NewGuid():N}")
            .Options;
        return new ApplicationDbContext(opts);
    }

    private static Guid SeedClassesAndStudents(
        ApplicationDbContext db,
        out Guid mathClassId,
        out Guid physicsClassId,
        out Guid trialClassId)
    {
        var company = new Company { Name = "MOLY", Code = "MOLY" };
        db.Companies.Add(company);

        var course = new Course { CompanyId = company.Id, CourseSourceId = "c1", Title = "Khóa học CSCA tháng 10" };
        db.Courses.Add(course);

        var mathClass = new CscaClass
        {
            CompanyId = company.Id,
            CourseId = course.Id,
            Code = "CSCA-2026-01",
            Name = "Toán CSCA - Lớp 01",
            Batch = "Đợt 1",
            ClassType = "LIVE",
            MolySubjectCode = "MATH",
            TuitionFee = 2_000_000m,
            EndDate = DateTime.UtcNow.AddDays(60),
            Status = "Active"
        };
        var physicsClass = new CscaClass
        {
            CompanyId = company.Id,
            CourseId = course.Id,
            Code = "CSCA-2026-02",
            Name = "Vật Lý CSCA - Lớp 02",
            Batch = "Đợt 1",
            ClassType = "LIVE",
            MolySubjectCode = "PHYSICS",
            TuitionFee = 2_000_000m,
            EndDate = DateTime.UtcNow.AddDays(10), // EndingSoon!
            Status = "Active"
        };
        var trialClass = new CscaClass
        {
            CompanyId = company.Id,
            CourseId = course.Id,
            Code = "CSCA-2026-03",
            Name = "Lớp học thử toán CSCA",
            Batch = "Đợt 1",
            ClassType = "LIVE",
            MolySubjectCode = "MATH",
            TuitionFee = 0m,
            Status = "Active"
        };
        db.CscaClasses.AddRange(mathClass, physicsClass, trialClass);

        db.CscaClassStudents.AddRange(
            new CscaClassStudent { ClassId = mathClass.Id, StudentName = "Nguyễn Đa Môn", Email = "multi@student.vn", PaidAmount = 2_000_000m, PaymentStatus = PaymentStatus.Paid },
            new CscaClassStudent { ClassId = physicsClass.Id, StudentName = "Nguyễn Đa Môn", Email = "multi@student.vn", PaidAmount = 1_000_000m, PaymentStatus = PaymentStatus.Partial },
            new CscaClassStudent { ClassId = physicsClass.Id, StudentName = "Trần Mới", Email = "new@student.vn", PaidAmount = 2_000_000m, PaymentStatus = PaymentStatus.Paid },
            new CscaClassStudent { ClassId = trialClass.Id, StudentName = "Lê Học Thử", Email = "trial@student.vn", PaidAmount = 0m, PaymentStatus = PaymentStatus.Paid }
        );

        db.SaveChanges();
        mathClassId = mathClass.Id;
        physicsClassId = physicsClass.Id;
        trialClassId = trialClass.Id;
        return company.Id;
    }

    private sealed class StubCurrentUser(Guid companyId, Guid? businessUnitId = null) : ICurrentUserService
    {
        public Guid? UserId => Guid.NewGuid();
        public string? Username => "admin.test";
        public Guid? CompanyId => companyId;
        public Guid? BusinessUnitId => businessUnitId;
        public IReadOnlyList<string> Roles => ["SuperAdmin"];
        public IReadOnlyList<string> Permissions => [];
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => true;
    }

    private sealed class FakeMolyStudioVipClient : IMolyStudioVipClient
    {
        public bool IsConfigured => true;
        public List<MolyStudioLookupUser> LookupData { get; init; } = [];
        public Dictionary<string, string> EmailWarningsByEmail { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public List<MolyStudioGrantRequestItem> LastGrantBatch { get; private set; } = [];

        public Task<MolyStudioCatalogResult> GetCatalogAsync(CancellationToken ct = default)
            => Task.FromResult(new MolyStudioCatalogResult(
                true,
                "Connected",
                [new(1, "MATH", "Toán", "toan"), new(2, "PHYSICS", "Vật lý", "vat-ly")],
                []));

        public Task<IReadOnlyList<MolyStudioLookupUser>> LookupEmailsAsync(IReadOnlyList<string> emails, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<MolyStudioLookupUser>>(LookupData);

        public Task<MolyStudioBatchGrantResult> GrantBatchAsync(string actorName, IReadOnlyList<MolyStudioGrantRequestItem> items, CancellationToken ct = default)
        {
            LastGrantBatch = items.ToList();
            var results = items.Select(i =>
            {
                var exists = LookupData.Any(u => u.EmailNormalized == i.Email.ToLowerInvariant() && u.ExistsInMoly);
                var hasWarning = EmailWarningsByEmail.TryGetValue(i.Email, out var warning);
                return new MolyStudioGrantResultItem(
                    i.Email,
                    true,
                    exists ? "granted" : "pending_created",
                    exists ? "Đã cấp" : "Đã tạo Pending",
                    exists ? 10 : null,
                    DateTime.UtcNow.AddDays(i.DurationDays),
                    i.AllowedSubjects,
                    exists ? null : [501],
                    EmailSent: i.SendEmail && !hasWarning,
                    EmailWarning: hasWarning ? warning : null);
            }).ToList();
            return Task.FromResult(new MolyStudioBatchGrantResult(true, results));
        }

        public bool LastRevokeAllSources { get; private set; } = true;

        public Task<RevokeMolyVipResponseDto> RevokeAsync(
            string email,
            bool cancelPending,
            string actorName,
            string? reason = null,
            bool revokeAllSources = false,
            CancellationToken ct = default)
        {
            LastRevokeAllSources = revokeAllSources;
            return Task.FromResult(new RevokeMolyVipResponseDto(true, "Revoked", 10, 0));
        }
    }
}
