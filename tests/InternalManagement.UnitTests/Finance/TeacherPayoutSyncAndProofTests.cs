using System.Text;
using FluentAssertions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace InternalManagement.UnitTests.Finance;

public sealed class TeacherPayoutSyncAndProofTests
{
    [Fact]
    public async Task PayTeacher_PartialThenFinal_SyncsBothToLmsAndBuildsPayoutHistory()
    {
        await using var db = NewDb();
        var (company, employee, _) = await SeedTeacherWithTwoSessionsAsync(db);
        var pushedUpdates = new List<LmsTeacherSettlementUpdate>();
        var lmsClient = new Mock<ICscaCourseLmsClient>();
        lmsClient
            .Setup(x => x.UpdateTeacherSettlementAsync(
                It.IsAny<LmsTeacherSettlementUpdate>(),
                It.IsAny<LmsOutboundRequestContext>(),
                It.IsAny<CancellationToken>()))
            .Callback<LmsTeacherSettlementUpdate, LmsOutboundRequestContext, CancellationToken>((u, _, _) => pushedUpdates.Add(u))
            .Returns(Task.CompletedTask);

        var service = CreateService(db, company.Id, lmsClient.Object);

        // Step 1: Partial payment (600,000 out of 1,000,000)
        var partial = await service.PayTeacherAsync(new PayTeacherRequest(
            EmployeeId: employee.Id,
            Amount: 600_000m,
            PaidAt: new DateTime(2026, 11, 15, 4, 0, 0, DateTimeKind.Utc),
            Description: "Chuyển trước đợt 1",
            IdempotencyKey: "pay-partial-1",
            PaymentMethod: "BankTransfer",
            TransferReference: "FT-PARTIAL-01",
            PeriodLabel: "T11/2026"), CancellationToken.None);

        partial.Succeeded.Should().BeTrue();
        partial.Value!.SettledAmount.Should().Be(600_000m);
        partial.Value.UnpaidEarned.Should().Be(400_000m);
        partial.Value.PaymentStatus.Should().Be("partial");
        pushedUpdates.Should().HaveCount(1);
        pushedUpdates[0].PaymentStatus.Should().Be("partial");
        pushedUpdates[0].Period.Should().Be("all");
        pushedUpdates[0].PaidAmount.Should().Be(600_000m);
        pushedUpdates[0].RemainingAmount.Should().Be(400_000m);
        pushedUpdates[0].PaymentEvent.Should().NotBeNull();
        pushedUpdates[0].PaymentEvent!.CashAmount.Should().Be(600_000m);
        pushedUpdates[0].PaymentEvent!.RemainingAfter.Should().Be(400_000m);

        var repeatedRef = await service.PayTeacherAsync(new PayTeacherRequest(
            employee.Id, 100_000m, IdempotencyKey: "different-client-key", TransferReference: " ft-partial-01 "), default);
        repeatedRef.Succeeded.Should().BeFalse();
        (await db.TeacherPayments.CountAsync()).Should().Be(1);

        // Step 2: Final payment (remaining 400,000)
        var finalPay = await service.PayTeacherAsync(new PayTeacherRequest(
            EmployeeId: employee.Id,
            Amount: 400_000m,
            PaidAt: new DateTime(2026, 11, 28, 4, 0, 0, DateTimeKind.Utc),
            Description: "Chuyển tất toán đợt 2",
            IdempotencyKey: "pay-final-2",
            PaymentMethod: "BankTransfer",
            TransferReference: "FT-FINAL-02",
            PeriodLabel: "T11/2026"), CancellationToken.None);

        finalPay.Succeeded.Should().BeTrue();
        finalPay.Value!.SettledAmount.Should().Be(1_000_000m);
        finalPay.Value.UnpaidEarned.Should().Be(0m);
        finalPay.Value.PaymentStatus.Should().Be("paid");
        pushedUpdates.Should().HaveCount(2);
        pushedUpdates[1].PaymentStatus.Should().Be("paid");
        pushedUpdates[1].PaidAmount.Should().Be(1_000_000m);
        pushedUpdates[1].RemainingAmount.Should().Be(0m);

        // Workspace report includes complete payout history
        var report = await service.GetWorkspaceAsync(new DateTime(2026, 11, 1), 3, 100, 1, 0, CancellationToken.None);
        report.Succeeded.Should().BeTrue();
        report.Value!.TeacherPaymentHistories.Should().HaveCount(2);
        report.Value.TeacherSettlementLinks.Sum(x => x.Amount).Should().Be(1_000_000m);
        report.Value.TeacherPaymentHistories[0].CashAmount.Should().Be(400_000m);
        report.Value.TeacherPaymentHistories[0].RemainingAfterThis.Should().Be(0m);
        report.Value.TeacherPaymentHistories[0].LmsSyncStatus.Should().Be("Synced");
        report.Value.TeacherPaymentHistories[1].CashAmount.Should().Be(600_000m);
        report.Value.TeacherPaymentHistories[1].RemainingAfterThis.Should().Be(400_000m);
    }

    [Fact]
    public async Task PayTeacher_WithBonusDeductionAndCloudinaryProof_UploadsAndSyncsProofUrlToLms()
    {
        await using var db = NewDb();
        var (company, employee, _) = await SeedTeacherWithTwoSessionsAsync(db);
        var pushedUpdates = new List<LmsTeacherSettlementUpdate>();
        var lmsClient = new Mock<ICscaCourseLmsClient>();
        lmsClient
            .Setup(x => x.UpdateTeacherSettlementAsync(
                It.IsAny<LmsTeacherSettlementUpdate>(),
                It.IsAny<LmsOutboundRequestContext>(),
                It.IsAny<CancellationToken>()))
            .Callback<LmsTeacherSettlementUpdate, LmsOutboundRequestContext, CancellationToken>((u, _, _) => pushedUpdates.Add(u))
            .Returns(Task.CompletedTask);

        var fileStorage = new Mock<IFileStorageService>();
        fileStorage
            .Setup(x => x.UploadAsync(
                It.IsAny<Stream>(),
                "bill-ck.png",
                "image/png",
                It.IsAny<long>(),
                It.Is<string>(f => f.StartsWith("teacher-payroll-proofs/", StringComparison.Ordinal)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<StoredFileResult>.Success(new StoredFileResult(
                "https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png",
                "teacher-payroll-proofs/bill-ck",
                "image",
                "png",
                4096)));

        var service = CreateService(db, company.Id, lmsClient.Object, fileStorage.Object);

        // Pay full net = 1,000,000 + 200,000 bonus - 50,000 deduction = 1,150,000
        var paid = await service.PayTeacherAsync(new PayTeacherRequest(
            EmployeeId: employee.Id,
            Amount: 1_150_000m,
            PaidAt: new DateTime(2026, 11, 29, 4, 0, 0, DateTimeKind.Utc),
            Description: "Chuyển đủ kèm thưởng/khấu trừ",
            IdempotencyKey: "pay-bonus-proof",
            BonusAmount: 200_000m,
            DeductionAmount: 50_000m), CancellationToken.None);

        paid.Succeeded.Should().BeTrue();
        paid.Value!.BonusAmount.Should().Be(200_000m);
        paid.Value.DeductionAmount.Should().Be(50_000m);
        paid.Value.UnpaidEarned.Should().Be(0m);
        paid.Value.LatestPaymentId.Should().NotBeNull();

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-png-content"));
        var proof = await service.UploadTeacherPaymentProofAsync(
            paid.Value.LatestPaymentId!.Value,
            stream,
            "bill-ck.png",
            "image/png",
            stream.Length,
            CancellationToken.None);

        proof.Succeeded.Should().BeTrue();
        proof.Value!.ProofUrl.Should().Be("https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png");
        (await db.Documents.SingleAsync()).EntityType.Should().Be("TeacherPayment");
        pushedUpdates.Last().ProofUrl.Should().Be("https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png");
        pushedUpdates.Last().PaymentEvent!.ProofUrl.Should().Be("https://res.cloudinary.com/moly/image/upload/v1/bill-ck.png");
    }

    [Fact]
    public async Task NewSessionAfterFullSettlement_BecomesUnpaidAgainWithoutLosingPreviousPayment()
    {
        await using var db = NewDb();
        var (company, employee, _) = await SeedTeacherWithTwoSessionsAsync(db);
        var service = CreateService(db, company.Id);

        var paid = await service.PayTeacherAsync(new PayTeacherRequest(
            employee.Id, 1_000_000m, IdempotencyKey: "pay-all-first"), CancellationToken.None);
        paid.Succeeded.Should().BeTrue();
        paid.Value!.UnpaidEarned.Should().Be(0m);

        // Later a new completed session arrives from LMS
        db.CscaTeacherCostSnapshots.Add(new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id,
            EmployeeId = employee.Id,
            SourceSystem = "CSCA_COURSE",
            SourceKey = "csca:s3",
            TeacherLmsId = 99,
            TeacherName = employee.FullName,
            ClassSourceId = "cls-1",
            ClassLmsId = 10,
            ClassTitle = "CSCA K1",
            SessionSourceId = "ses-3",
            SessionLmsId = 103,
            StartTime = new DateTime(2026, 12, 2, 11, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 12, 2, 13, 0, 0, DateTimeKind.Utc),
            Status = "ended",
            IsCompleted = true,
            DurationHours = 2m,
            EffectiveHourlyRate = 250_000m,
            AccruedAmount = 500_000m,
            ProjectedAmount = 500_000m,
            PaymentStatus = "pending",
            SourceCalculatedAt = DateTime.UtcNow,
            SyncedAt = DateTime.UtcNow,
            IsCurrent = true
        });
        await db.SaveChangesAsync();

        var afterNewSession = (await service.GetTeacherCostsAsync(CancellationToken.None)).Value!.Single();
        afterNewSession.EarnedAmount.Should().Be(1_500_000m);
        afterNewSession.SettledAmount.Should().Be(1_000_000m);
        afterNewSession.UnpaidEarned.Should().Be(500_000m);
        afterNewSession.PaymentStatus.Should().Be("partial");
    }

    [Fact]
    public async Task UpdateTeacherPayrollFullAsync_EditsSessionsRatesBonusDeductionAndSyncsToLms()
    {
        await using var db = NewDb();
        var (company, employee, snapshots) = await SeedTeacherWithTwoSessionsAsync(db);
        LmsTeacherPayrollFullEditRequest? pushed = null;
        var lmsClient = new Mock<ICscaCourseLmsClient>();
        lmsClient
            .Setup(x => x.ApplyTeacherPayrollFullEditAsync(
                It.IsAny<LmsTeacherPayrollFullEditRequest>(),
                It.IsAny<LmsOutboundRequestContext>(),
                It.IsAny<CancellationToken>()))
            .Callback<LmsTeacherPayrollFullEditRequest, LmsOutboundRequestContext, CancellationToken>((req, _, _) => pushed = req)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, company.Id, lmsClient.Object);
        var result = await service.UpdateTeacherPayrollFullAsync(
            employee.Id,
            new UpdateTeacherPayrollFullRequest(
                TeacherHourlyRate: 300_000m,
                SalaryVisibleToTeacher: true,
                BonusAmount: 150_000m,
                DeductionAmount: 50_000m,
                PaymentStatus: null,
                SettlementNotes: "Chốt full từ bảng lương Internal",
                ClassOverrides: [new UpdateTeacherClassRateRequest(10, 300_000m)],
                SessionOverrides:
                [
                    new UpdateTeacherSessionSalaryRequest(
                        snapshots[0].Id, 101, DurationHours: 2.5m, HourlyRateOverride: 300_000m,
                        CustomAmount: 700_000m, IsPayable: true, IsCompletedOverride: true, Note: "Cộng phụ cấp 50k"),
                    new UpdateTeacherSessionSalaryRequest(
                        snapshots[1].Id, 102, IsPayable: false, IsCompletedOverride: false, Note: "Nghỉ không tính công")
                ]),
            CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.Value!.SyncedToLms.Should().BeTrue();
        result.Value.Teacher.GrossEarnedAmount.Should().Be(700_000m);
        result.Value.Teacher.BonusAmount.Should().Be(150_000m);
        result.Value.Teacher.DeductionAmount.Should().Be(50_000m);
        result.Value.Teacher.EarnedAmount.Should().Be(800_000m);
        result.Value.Teacher.SalaryVisibleToTeacher.Should().BeTrue();
        result.Value.Teacher.HourlyRate.Should().Be(300_000m);

        var reloadedEmp = await db.Employees.FindAsync(employee.Id);
        reloadedEmp!.PartTimeUnitRate.Should().Be(300_000m);

        pushed.Should().NotBeNull();
        pushed!.TeacherLmsId.Should().Be(99);
        pushed.TeacherHourlyRate.Should().Be(300_000m);
        pushed.SalaryVisibleToTeacher.Should().BeTrue();
        pushed.SessionOverrides.Should().HaveCount(2);
        pushed.SessionOverrides![0].CustomAmount.Should().Be(700_000m);
        pushed.SessionOverrides[1].IsPayable.Should().BeFalse();
        pushed.Settlement!.BonusAmount.Should().Be(150_000m);
        pushed.Settlement.DeductionAmount.Should().Be(50_000m);
        pushed.Settlement.RemainingAmount.Should().Be(800_000m);
    }

    [Fact]
    public async Task CreateTeacherPayrollAsync_WithZeroSessions_PersistsManualSheetAndAppearsInWorkspace()
    {
        await using var db = NewDb();
        var (company, employee) = await SeedEmployeeWithoutSessionsAsync(db);
        var lmsClient = new Mock<ICscaCourseLmsClient>(MockBehavior.Strict);
        var service = CreateService(db, company.Id, lmsClient.Object);

        var created = await service.CreateTeacherPayrollAsync(
            new CreateTeacherPayrollRequest(
                EmployeeId: employee.Id,
                TeacherHourlyRate: 220_000m,
                SalaryVisibleToTeacher: false,
                BonusAmount: 100_000m,
                DeductionAmount: 0m,
                SettlementNotes: "Bảng lương thủ công chưa có buổi LMS",
                InitialSessions: []),
            CancellationToken.None);

        created.Succeeded.Should().BeTrue();
        created.Value!.SyncedToLms.Should().BeFalse();
        created.Value.LmsSyncWarning.Should().BeNull();
        created.Value.Teacher.TotalSessionCount.Should().Be(0);
        created.Value.Teacher.HourlyRate.Should().Be(220_000m);
        created.Value.Teacher.BonusAmount.Should().Be(100_000m);
        created.Value.Teacher.EarnedAmount.Should().Be(100_000m);
        created.Value.Teacher.HasLmsSessions.Should().BeFalse();
        created.Value.Teacher.HasManualSessions.Should().BeFalse();

        var workspace = await service.GetWorkspaceAsync(new DateTime(2026, 8, 1), 3, 100, 1, 0, CancellationToken.None);
        workspace.Succeeded.Should().BeTrue();
        workspace.Value!.TeacherCosts.Should().ContainSingle(x => x.EmployeeId == employee.Id);
        // The internal manual:sheet marker must never leak into session rows
        workspace.Value.TeacherSessionDetails.Should().BeEmpty();
        lmsClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateAndEditManualPayroll_UpdatesManualTitlesAndPaysWithoutLmsWarning()
    {
        await using var db = NewDb();
        var (company, employee) = await SeedEmployeeWithoutSessionsAsync(db);
        var lmsClient = new Mock<ICscaCourseLmsClient>(MockBehavior.Strict);
        var service = CreateService(db, company.Id, lmsClient.Object);

        var created = await service.CreateTeacherPayrollAsync(
            new CreateTeacherPayrollRequest(
                EmployeeId: employee.Id,
                TeacherHourlyRate: 200_000m,
                InitialSessions:
                [
                    new AddTeacherManualSessionRequest(
                        ClassLmsId: 0,
                        ClassTitle: "Lớp Toán K1",
                        CourseTitle: null,
                        SessionTitle: "Buổi 1",
                        TeachingRole: "lead",
                        StartTimeUtc: new DateTime(2026, 8, 3, 13, 0, 0, DateTimeKind.Utc),
                        EndTimeUtc: new DateTime(2026, 8, 3, 15, 0, 0, DateTimeKind.Utc),
                        DurationHours: 2m,
                        HourlyRate: 200_000m,
                        IsPayable: true,
                        Note: "Tạo thủ công"),
                    new AddTeacherManualSessionRequest(
                        ClassLmsId: 0,
                        ClassTitle: "Lớp Toán K1",
                        CourseTitle: null,
                        SessionTitle: "Buổi 2",
                        TeachingRole: "lead",
                        StartTimeUtc: new DateTime(2026, 8, 5, 13, 0, 0, DateTimeKind.Utc),
                        EndTimeUtc: new DateTime(2026, 8, 5, 15, 0, 0, DateTimeKind.Utc),
                        DurationHours: 2m,
                        HourlyRate: 200_000m,
                        IsPayable: false,
                        Note: "Lịch dự kiến")
                ]),
            CancellationToken.None);

        created.Succeeded.Should().BeTrue();
        created.Value!.LmsSyncWarning.Should().BeNull();
        created.Value.Teacher.GrossEarnedAmount.Should().Be(400_000m);
        created.Value.Teacher.FutureProjectedAmount.Should().Be(400_000m);
        created.Value.Teacher.HasManualSessions.Should().BeTrue();
        created.Value.Teacher.HasLmsSessions.Should().BeFalse();

        var workspaceBefore = await service.GetWorkspaceAsync(new DateTime(2026, 8, 1), 3, 100, 1, 0, CancellationToken.None);
        var session1 = workspaceBefore.Value!.TeacherSessionDetails.Single(x => x.SessionTitle == "Buổi 1");

        var edited = await service.UpdateTeacherPayrollFullAsync(
            employee.Id,
            new UpdateTeacherPayrollFullRequest(
                SessionOverrides:
                [
                    new UpdateTeacherSessionSalaryRequest(
                        SnapshotId: session1.SnapshotId,
                        SessionLmsId: 0,
                        DurationHours: 2.5m,
                        HourlyRateOverride: 250_000m,
                        IsPayable: true,
                        IsCompletedOverride: true,
                        Note: "Dạy kéo dài 2.5h",
                        ClassTitle: "CSCA Toán K3",
                        SessionTitle: "Buổi 1 · Khai giảng")
                ]),
            CancellationToken.None);

        edited.Succeeded.Should().BeTrue();
        edited.Value!.SyncedToLms.Should().BeFalse();
        edited.Value.LmsSyncWarning.Should().BeNull();
        edited.Value.Teacher.GrossEarnedAmount.Should().Be(625_000m);

        var workspaceAfter = await service.GetWorkspaceAsync(new DateTime(2026, 8, 1), 3, 100, 1, 0, CancellationToken.None);
        var updatedSession = workspaceAfter.Value!.TeacherSessionDetails.Single(x => x.SnapshotId == session1.SnapshotId);
        updatedSession.ClassTitle.Should().Be("CSCA Toán K3");
        updatedSession.SessionTitle.Should().Be("Buổi 1 · Khai giảng");
        updatedSession.AccruedAmount.Should().Be(625_000m);
        lmsClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DeleteTeacherPayrollAsync_RemovesManualSheetAllowsRecreate_AndBlocksWhenPaymentsExist()
    {
        await using var db = NewDb();
        var (company, employee) = await SeedEmployeeWithoutSessionsAsync(db);
        var service = CreateService(db, company.Id);

        var firstCreate = await service.CreateTeacherPayrollAsync(
            new CreateTeacherPayrollRequest(
                EmployeeId: employee.Id,
                TeacherHourlyRate: 200_000m,
                InitialSessions:
                [
                    new AddTeacherManualSessionRequest(0, "Lớp A", null, "Buổi 1", "lead",
                        new DateTime(2026, 8, 3, 13, 0, 0, DateTimeKind.Utc),
                        new DateTime(2026, 8, 3, 15, 0, 0, DateTimeKind.Utc), 2m, 200_000m),
                    new AddTeacherManualSessionRequest(0, "Lớp A", null, "Buổi 2", "lead",
                        new DateTime(2026, 8, 5, 13, 0, 0, DateTimeKind.Utc),
                        new DateTime(2026, 8, 5, 15, 0, 0, DateTimeKind.Utc), 2m, 200_000m)
                ]),
            CancellationToken.None);
        firstCreate.Succeeded.Should().BeTrue();

        var deleted = await service.DeleteTeacherPayrollAsync(employee.Id, manualOnly: false, CancellationToken.None);
        deleted.Succeeded.Should().BeTrue();
        deleted.Value!.RemovedManualSessions.Should().Be(2);
        deleted.Value.RemovedPayrollSheet.Should().BeTrue();

        var afterDelete = await service.GetTeacherCostsAsync(CancellationToken.None);
        afterDelete.Value!.Should().NotContain(x => x.EmployeeId == employee.Id);

        // Re-create payroll for the same employee (verifies manual:sheet marker upsert)
        var recreated = await service.CreateTeacherPayrollAsync(
            new CreateTeacherPayrollRequest(
                EmployeeId: employee.Id,
                TeacherHourlyRate: 200_000m,
                InitialSessions:
                [
                    new AddTeacherManualSessionRequest(0, "Lớp B", null, "Buổi 1", "lead",
                        new DateTime(2026, 8, 10, 13, 0, 0, DateTimeKind.Utc),
                        new DateTime(2026, 8, 10, 15, 0, 0, DateTimeKind.Utc), 2m, 200_000m)
                ]),
            CancellationToken.None);
        recreated.Succeeded.Should().BeTrue();
        recreated.Value!.Teacher.EarnedAmount.Should().Be(400_000m);

        var paid = await service.PayTeacherAsync(new PayTeacherRequest(
            EmployeeId: employee.Id,
            Amount: 400_000m,
            PaidAt: new DateTime(2026, 8, 15, 4, 0, 0, DateTimeKind.Utc),
            Description: "Trả lương buổi thủ công",
            IdempotencyKey: "pay-manual-block-delete"), CancellationToken.None);
        paid.Succeeded.Should().BeTrue();

        var blockedDelete = await service.DeleteTeacherPayrollAsync(employee.Id, manualOnly: false, CancellationToken.None);
        blockedDelete.Succeeded.Should().BeFalse();
        blockedDelete.Errors.Should().Contain(message => message.Contains("lịch sử chuyển lương"));
    }

    private static async Task<(Company, Employee)> SeedEmployeeWithoutSessionsAsync(ApplicationDbContext db)
    {
        var company = new Company { Code = "MOLY", Name = "MOLY" };
        var employee = new Employee
        {
            CompanyId = company.Id,
            EmployeeCode = "GV-MANUAL-01",
            FullName = "Trần Thị Thủ Công",
            Email = "gv.manual@example.com",
            Position = "Giáo viên",
            EmploymentType = InternalManagement.Domain.Enums.EmploymentType.PART_TIME,
            PartTimeUnitRate = 200_000m
        };
        db.AddRange(company, employee);
        await db.SaveChangesAsync();
        return (company, employee);
    }

    private static ApplicationDbContext NewDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase("TeacherPayoutSyncAndProof_" + Guid.NewGuid()).Options);

    private static FinanceWorkspaceService CreateService(
        ApplicationDbContext db,
        Guid companyId,
        ICscaCourseLmsClient? lmsClient = null,
        IFileStorageService? fileStorage = null)
    {
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(x => x.CompanyId).Returns(companyId);
        user.SetupGet(x => x.Username).Returns("ke-toan-a");
        return new FinanceWorkspaceService(db, user.Object, lmsClient: lmsClient, fileStorage: fileStorage);
    }

    private static async Task<(Company, Employee, List<CscaTeacherCostSnapshot>)> SeedTeacherWithTwoSessionsAsync(ApplicationDbContext db)
    {
        var company = new Company { Code = "MOLY", Name = "MOLY" };
        var employee = new Employee
        {
            CompanyId = company.Id,
            EmployeeCode = "GV-99",
            FullName = "Nguyễn Văn Dạy",
            Email = "gv99@example.com",
            BankName = "Vietcombank",
            BankAccountNumber = "0123456789",
            BankAccountHolder = "NGUYEN VAN DAY"
        };
        var s1 = new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id,
            EmployeeId = employee.Id,
            SourceSystem = "CSCA_COURSE",
            SourceKey = "csca:s1",
            TeacherLmsId = 99,
            TeacherName = employee.FullName,
            ClassSourceId = "cls-1",
            ClassLmsId = 10,
            ClassTitle = "CSCA K1",
            SessionSourceId = "ses-1",
            SessionLmsId = 101,
            StartTime = new DateTime(2026, 11, 5, 11, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 5, 13, 0, 0, DateTimeKind.Utc),
            Status = "ended",
            IsCompleted = true,
            DurationHours = 2m,
            EffectiveHourlyRate = 250_000m,
            AccruedAmount = 500_000m,
            ProjectedAmount = 500_000m,
            PaymentStatus = "pending",
            SourceCalculatedAt = DateTime.UtcNow,
            SyncedAt = DateTime.UtcNow,
            IsCurrent = true
        };
        var s2 = new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id,
            EmployeeId = employee.Id,
            SourceSystem = "CSCA_COURSE",
            SourceKey = "csca:s2",
            TeacherLmsId = 99,
            TeacherName = employee.FullName,
            ClassSourceId = "cls-1",
            ClassLmsId = 10,
            ClassTitle = "CSCA K1",
            SessionSourceId = "ses-2",
            SessionLmsId = 102,
            StartTime = new DateTime(2026, 11, 10, 11, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 10, 13, 0, 0, DateTimeKind.Utc),
            Status = "ended",
            IsCompleted = true,
            DurationHours = 2m,
            EffectiveHourlyRate = 250_000m,
            AccruedAmount = 500_000m,
            ProjectedAmount = 500_000m,
            PaymentStatus = "pending",
            SourceCalculatedAt = DateTime.UtcNow,
            SyncedAt = DateTime.UtcNow,
            IsCurrent = true
        };
        db.AddRange(company, employee, s1, s2);
        await db.SaveChangesAsync();
        return (company, employee, [s1, s2]);
    }
}
