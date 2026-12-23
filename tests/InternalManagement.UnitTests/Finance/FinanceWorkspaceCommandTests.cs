using FluentAssertions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.HrPayroll.DTOs;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InternalManagement.UnitTests.Finance;

public sealed class FinanceWorkspaceCommandTests
{
    [Fact]
    public async Task TuitionReview_GroupsLinkedEnrollments_SeparatesNames_AndReconcilesBankReceipts()
    {
        await using var db = NewDb();
        var (company, student) = await SeedStudent(db);
        var profile = Guid.NewGuid();
        student.PartyId = profile;
        var other = new CscaClass { CompanyId = company.Id, Course = student.Class.Course, Code = "B", Name = "Second", TuitionFee = 700 };
        db.AddRange(other,
            new CscaClassStudent { Class = other, StudentName = student.StudentName, PartyId = profile, DiscountAmount = 100 },
            new CscaClassStudent { Class = other, StudentName = student.StudentName, PartyId = Guid.NewGuid() },
            new CscaClassStudent { Class = other, StudentName = "Cancelled", PaymentStatus = PaymentStatus.Cancelled });
        var bank = new InternalManagement.Domain.Entities.Integration.SePayBankTransaction
        {
            CompanyId = company.Id, TransferType = "in", TransferAmount = 200,
            TransactionDateUtc = DateTime.UtcNow, ReferenceCode = "FT-42"
        };
        db.SePayBankTransactions.Add(bank);
        await db.SaveChangesAsync();
        var service = Service(db, company.Id);
        (await service.RecordReceiptAsync(student.Id, new(300, IdempotencyKey: "r1"), default)).Succeeded.Should().BeTrue();
        (await service.RecordReceiptAsync(student.Id, new(100, IdempotencyKey: "r2"), default)).Succeeded.Should().BeTrue();
        (await service.RecordRefundAsync(student.Id, new(50, IdempotencyKey: "refund"), default)).Succeeded.Should().BeTrue();
        var user = Mock.Of<ICurrentUserService>(u => u.CompanyId == company.Id);
        var reconcile = new BankReconciliationService(db, user, new AccountingAndApService(db, user, []), service);
        (await reconcile.ApplyMatchAsync(bank.Id, new("CscaClassStudent", student.Id))).Succeeded.Should().BeTrue();
        (await reconcile.ApplyMatchAsync(bank.Id, new("CscaClassStudent", student.Id))).Succeeded.Should().BeFalse();
        var rows = (await service.GetTuitionReviewAsync(default)).Value!.Enrollments;
        rows.Should().HaveCount(3);
        rows.Select(x => x.ProfileId).Distinct().Should().HaveCount(2);
        rows.Should().OnlyContain(x => x.NeedsReview);
        rows.Where(x => x.ProfileId == profile).Sum(x => x.Balance.OutstandingAmount).Should().Be(850);
        var a = rows.Single(x => x.Balance.StudentId == student.Id);
        a.Entries.Should().HaveCount(5);
        a.Entries.Sum(e => e.Amount).Should().Be(750);
        a.Balance.PaidAmount.Should().Be(750);
        (await db.StudentReceipts.CountAsync()).Should().Be(3);
        (await db.FinanceTransactions.CountAsync()).Should().Be(4);
        (await service.RecordReceiptAsync(student.Id, new(250, IdempotencyKey: "r3"), default)).Succeeded.Should().BeTrue();
        (await service.GetTuitionReviewAsync(default)).Value!.Enrollments
            .Single(x => x.Balance.StudentId == student.Id).Balance.OutstandingAmount.Should().Be(0);
        (await Service(db, company.Id, Guid.NewGuid()).GetTuitionReviewAsync(default)).Value!.Enrollments.Should().BeEmpty();
    }

    [Fact]
    public async Task Receivable_ReadIsPure_AndReceiptsAndRefundsKeepNetDebtAndLedgerHistory()
    {
        await using var db = NewDb();
        var (company, student) = await SeedStudent(db);
        var classAllocation = new ProfitAllocation { CompanyId = company.Id, ReferenceType = nameof(CscaClass), ReferenceId = student.ClassId, IncomeAmount = 200, ExpenseAmount = 50 };
        db.ProfitAllocations.Add(classAllocation); await db.SaveChangesAsync();
        var service = Service(db, company.Id);
        var initial = await service.GetReceivablesAsync(default);
        initial.Value!.Single().OutstandingAmount.Should().Be(800);
        (await db.StudentReceivables.CountAsync()).Should().Be(0);

        var receipt = new RecordStudentReceiptRequest(300, IdempotencyKey: "receipt-1");
        var first = await service.RecordReceiptAsync(student.Id, receipt, default);
        var retry = await service.RecordReceiptAsync(student.Id, receipt, default);
        first.Succeeded.Should().BeTrue(); retry.Succeeded.Should().BeTrue();
        (await service.CheckCashAsync(new("receipt", receipt.IdempotencyKey!), default)).Value!.Recorded.Should().BeTrue();
        (await service.CheckCashAsync(new("receipt", "missing"), default)).Value!.Recorded.Should().BeFalse();
        first.Value!.PaidAmount.Should().Be(500);
        first.Value.OutstandingAmount.Should().Be(500);
        (await db.StudentReceipts.CountAsync()).Should().Be(1);
        var storedReceipt = await db.StudentReceipts.SingleAsync();
        (await db.FinanceTransactions.SingleAsync()).Id.Should().Be(storedReceipt.FinanceTransactionId!.Value);
        (await db.BusinessDocuments.CountAsync()).Should().Be(1);

        var refundRequest = new RecordStudentRefundRequest(100, IdempotencyKey: "refund-1");
        var refund = await service.RecordRefundAsync(student.Id, refundRequest, default);
        (await service.RecordRefundAsync(student.Id, refundRequest, default)).Succeeded.Should().BeTrue();
        refund.Value!.PaidAmount.Should().Be(400);
        refund.Value.OutstandingAmount.Should().Be(600);
        student.PaidAmount.Should().Be(400);
        classAllocation.IncomeAmount.Should().Be(400);
        classAllocation.ExpenseAmount.Should().Be(50);
        (await db.FinanceTransactions.CountAsync()).Should().Be(2);
        (await service.RecordReceiptAsync(student.Id, receipt with { Amount = 301 }, default)).Succeeded.Should().BeFalse();
        (await service.RecordRefundAsync(student.Id, new(401, IdempotencyKey: "too-much"), default)).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task AdvanceApplicationIsNonCash_AndConsumedAdvanceCannotBeReturned()
    {
        await using var db = NewDb();
        var (company, employee, snapshot) = await SeedTeacher(db);
        var service = Service(db, company.Id);
        var advanceRequest = new IssueTeacherAdvanceRequest(employee.Id, 600, IdempotencyKey: "advance-1");
        (await service.IssueAdvanceAsync(advanceRequest, default)).Succeeded.Should().BeTrue();
        (await service.IssueAdvanceAsync(advanceRequest, default)).Succeeded.Should().BeTrue();
        var afterAdvance = await service.GetTeacherCostsAsync(default);
        afterAdvance.Value!.Single().AdvancesApplied.Should().Be(600, "earned teaching cost automatically consumes the oldest open advance");
        afterAdvance.Value.Single().RemainingAdvance.Should().Be(0);
        afterAdvance.Value.Single().UnpaidEarned.Should().Be(400);
        var payRequest = new PayTeacherRequest(employee.Id, 400, IdempotencyKey: "pay-1");
        var paid = await service.PayTeacherAsync(payRequest, default);
        paid.Succeeded.Should().BeTrue();
        paid.Value!.SettledAmount.Should().Be(1000);
        paid.Value.UnpaidEarned.Should().Be(0);
        paid.Value.RemainingAdvance.Should().Be(0);
        paid.Value.AdvancesApplied.Should().Be(600);
        (await service.PayTeacherAsync(payRequest, default)).Succeeded.Should().BeTrue();
        (await db.FinanceTransactions.CountAsync()).Should().Be(2);
        (await db.FinanceTransactions.SumAsync(x => x.Amount)).Should().Be(1000);
        (await db.TeacherPaymentAllocations.SumAsync(x => x.Amount)).Should().Be(1000, "cash (400) + persisted advance offset (600) settles the full snapshot");
        var advance = await db.TeacherAdvances.SingleAsync();
        advance.AppliedAmount.Should().Be(600);
        advance.Status.Should().Be("Settled");
        snapshot.PaymentStatus.Should().Be("paid");
        (await service.ReturnAdvanceAsync(advance.Id, new(1, IdempotencyKey: "return-consumed"), default)).Succeeded.Should().BeFalse();

        snapshot.PaymentStatus = "paid"; snapshot.PaidAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var afterSync = await service.GetTeacherCostsAsync(default);
        afterSync.Value!.Single().SettledAmount.Should().Be(1000, "later LMS paid flags cover the already allocated local settlement");
        (await service.PayTeacherAsync(new(employee.Id, 1, IdempotencyKey: "overpay"), default)).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task IssueAdvance_BeforeCourseStarts_AutoOffsetsWhenSessionsComplete_AndDoesNotDoubleDeductInLaterPayroll()
    {
        await using var db = NewDb();
        var company = new Company { Name = "MOLI", Code = "MOLI" };
        var cscaBu = new BusinessUnit { CompanyId = company.Id, Code = "CSCA", Name = "CSCA" };
        // New teacher with no BU and zero snapshots yet (course has not started)
        var teacher = new Employee
        {
            CompanyId = company.Id,
            BusinessUnitId = null,
            EmployeeCode = "MOLY-26999",
            FullName = "Giáo viên khóa mới",
            EmploymentType = EmploymentType.PART_TIME,
            PartTimeCalculationMethod = PartTimeCalculationMethod.HOURLY,
            PartTimeUnitRate = 500_000m,
            Status = "Active"
        };
        db.AddRange(company, cscaBu, teacher);
        await db.SaveChangesAsync();

        var service = Service(db, company.Id, cscaBu.Id);

        // 1. Issue 3,000,000 advance BEFORE any class/session starts
        var adv = await service.IssueAdvanceAsync(new IssueTeacherAdvanceRequest(
            teacher.Id, 3_000_000m, new DateTime(2026, 12, 1, 4, 0, 0, DateTimeKind.Utc),
            "Ứng trước dạy khóa Toán mới", "adv-new-course-1"), default);
        adv.Succeeded.Should().BeTrue();
        adv.Value!.EarnedAmount.Should().Be(0m);
        adv.Value.RemainingAdvance.Should().Be(3_000_000m);
        adv.Value.UnpaidEarned.Should().Be(0m);
        (await db.FinanceTransactions.CountAsync()).Should().Be(1);

        // 2. Course starts in Dec 2026: teacher completes 4,000,000 worth of sessions
        db.CscaTeacherCostSnapshots.Add(new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id,
            BusinessUnitId = cscaBu.Id,
            EmployeeId = teacher.Id,
            SourceSystem = "CSCA_COURSE",
            SourceKey = "csca:dec:s1",
            TeacherName = teacher.FullName,
            ClassSourceId = "cls-new",
            ClassTitle = "Toán T1",
            StartTime = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc),
            Status = "ended",
            IsCompleted = true,
            DurationHours = 8m,
            EffectiveHourlyRate = 500_000m,
            AccruedAmount = 4_000_000m,
            ProjectedAmount = 4_000_000m,
            PaymentStatus = "pending",
            IsCurrent = true
        });
        await db.SaveChangesAsync();

        var beforePay = (await service.GetTeacherCostsAsync(default)).Value!.Single(x => x.EmployeeId == teacher.Id);
        beforePay.EarnedAmount.Should().Be(4_000_000m);
        beforePay.AdvancesApplied.Should().Be(3_000_000m);
        beforePay.RemainingAdvance.Should().Be(0m);
        beforePay.UnpaidEarned.Should().Be(1_000_000m);

        // 3. Pay remaining 1,000,000 cash in Finance Workspace -> persists advance AppliedAmount = 3,000,000 & Settled
        var pay = await service.PayTeacherAsync(new PayTeacherRequest(
            teacher.Id, 1_000_000m, new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc),
            "Trả phần còn lại sau cấn ứng", "pay-new-course-1"), default);
        pay.Succeeded.Should().BeTrue();
        pay.Value!.UnpaidEarned.Should().Be(0m);
        pay.Value.SettledAmount.Should().Be(4_000_000m);
        pay.Value.PaymentStatus.Should().Be("paid");

        var storedAdv = await db.TeacherAdvances.SingleAsync();
        storedAdv.AppliedAmount.Should().Be(3_000_000m);
        storedAdv.Status.Should().Be("Settled");
        var storedPay = await db.TeacherPayments.SingleAsync();
        storedPay.Amount.Should().Be(1_000_000m);
        storedPay.AdvanceAppliedAmount.Should().Be(3_000_000m);
        (await db.FinanceTransactions.SumAsync(x => x.Amount)).Should().Be(4_000_000m);

        // 4. Next month (Jan 2027) a new 500k session completes; Payroll must NOT re-deduct the already settled 3,000,000 advance!
        db.CscaTeacherCostSnapshots.Add(new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id,
            BusinessUnitId = cscaBu.Id,
            EmployeeId = teacher.Id,
            SourceSystem = "CSCA_COURSE",
            SourceKey = "csca:jan:s2",
            TeacherName = teacher.FullName,
            ClassSourceId = "cls-new",
            ClassTitle = "Toán T1",
            StartTime = new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 1, 5, 11, 0, 0, DateTimeKind.Utc),
            Status = "ended",
            IsCompleted = true,
            DurationHours = 1m,
            EffectiveHourlyRate = 500_000m,
            AccruedAmount = 500_000m,
            ProjectedAmount = 500_000m,
            PaymentStatus = "pending",
            IsCurrent = true
        });
        await db.SaveChangesAsync();

        var userMock = new Mock<ICurrentUserService>();
        userMock.SetupGet(x => x.CompanyId).Returns(company.Id);
        userMock.SetupGet(x => x.BusinessUnitId).Returns(cscaBu.Id);
        userMock.SetupGet(x => x.Username).Returns("tester");
        var payroll = new PayrollService(db, userMock.Object, NullLogger<PayrollService>.Instance);
        var period = await payroll.CreatePayrollPeriodAsync(
            new CreatePayrollPeriodRequest("Lương T01/2027", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), cscaBu.Id), default);
        var calc = await payroll.CalculatePayrollAsync(period.Value!.Id, default);
        calc.Succeeded.Should().BeTrue();
        var slip = calc.Value!.Payslips.Single(x => x.EmployeeId == teacher.Id);
        slip.WorkEarnings.Should().Be(500_000m);
        slip.TotalDeductions.Should().Be(0m, "settled advance must never be deducted again in later payroll periods");
        slip.NetSalary.Should().Be(500_000m);
    }

    [Fact]
    public async Task PayTeacher_ZeroCashAdvanceOffset_SettlesPartialAdvanceAndMarksSessionPaid()
    {
        await using var db = NewDb();
        var (company, employee, snapshot) = await SeedTeacher(db); // accrued = 1000
        var service = Service(db, company.Id);

        // Advance 1,500 > earned 1,000
        (await service.IssueAdvanceAsync(new IssueTeacherAdvanceRequest(employee.Id, 1500, IdempotencyKey: "adv-big"), default)).Succeeded.Should().BeTrue();

        // Settle 0 cash to persist the 1,000 advance offset onto DB & mark snapshot paid
        var offset = await service.PayTeacherAsync(new PayTeacherRequest(employee.Id, 0, IdempotencyKey: "offset-only-1"), default);
        offset.Succeeded.Should().BeTrue();
        offset.Value!.UnpaidEarned.Should().Be(0m);
        offset.Value.RemainingAdvance.Should().Be(500m);
        offset.Value.AdvancesApplied.Should().Be(1000m);
        (await db.FinanceTransactions.CountAsync()).Should().Be(1, "zero-cash advance offset posts no extra cash transaction");
        var adv = await db.TeacherAdvances.SingleAsync();
        adv.AppliedAmount.Should().Be(1000m);
        adv.Status.Should().Be("Open");
        var pay = await db.TeacherPayments.SingleAsync();
        pay.Amount.Should().Be(0m);
        pay.AdvanceAppliedAmount.Should().Be(1000m);
        pay.PaymentMethod.Should().Be("AdvanceOffset");
        snapshot.PaymentStatus.Should().Be("paid");
    }

    [Fact]
    public async Task PartialPaymentStatusWithNonNullPaidAt_MustNotMarkAllEarnedAsPaid()
    {
        await using var db = NewDb();
        var company = new Company { Name = "MOLI", Code = "MOLI" };
        var teacher = new Employee { CompanyId = company.Id, EmployeeCode = "MOLY-26001", FullName = "Lê Bá Quang Sang" };
        var partialPaidAt = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        db.AddRange(company, teacher,
            new CscaTeacherCostSnapshot
            {
                CompanyId = company.Id, Employee = teacher, TeacherName = teacher.FullName,
                SourceSystem = "CSCA_COURSE", SourceKey = "s1",
                AccruedAmount = 4_000_000m, ProjectedAmount = 4_000_000m, IsCompleted = true,
                PaymentStatus = "partial", PaidAt = partialPaidAt, StartTime = DateTime.UtcNow.AddDays(-5), IsCurrent = true
            },
            new CscaTeacherCostSnapshot
            {
                CompanyId = company.Id, Employee = teacher, TeacherName = teacher.FullName,
                SourceSystem = "CSCA_COURSE", SourceKey = "s2",
                AccruedAmount = 5_200_000m, ProjectedAmount = 5_200_000m, IsCompleted = true,
                PaymentStatus = "partial", PaidAt = partialPaidAt, StartTime = DateTime.UtcNow.AddDays(-2), IsCurrent = true
            },
            new TeacherPayment
            {
                CompanyId = company.Id, EmployeeId = teacher.Id, Amount = 4_000_000m,
                PaidAt = partialPaidAt, Description = "Chuyển đợt 1", IdempotencyKey = "partial-sang-1"
            });
        await db.SaveChangesAsync();

        var service = Service(db, company.Id);
        var row = (await service.GetTeacherCostsAsync(default)).Value!.Single();
        row.EarnedAmount.Should().Be(9_200_000m);
        row.SettledAmount.Should().Be(4_000_000m, "partial status with PaidAt timestamp must never be treated as 100% settled");
        row.UnpaidEarned.Should().Be(5_200_000m);
        row.PaymentStatus.Should().Be("partial");
    }

    [Fact]
    public async Task PayoutHistory_IncludesBothSalaryPaymentsAndTeacherAdvances_WithBreakdown()
    {
        await using var db = NewDb();
        var (company, teacherA, _) = await SeedTeacher(db);
        var teacherB = new Employee { CompanyId = company.Id, EmployeeCode = "T2", FullName = "Hoàng Hà Chi" };
        db.Employees.Add(teacherB);
        await db.SaveChangesAsync();

        var service = Service(db, company.Id);
        var paid = await service.PayTeacherAsync(new PayTeacherRequest(
            teacherA.Id, 1_100m, new DateTime(2026, 12, 4, 4, 0, 0, DateTimeKind.Utc),
            "Trả lương + thưởng làm đề", "pay-a-1", BonusAmount: 200m, DeductionAmount: 100m), default);
        paid.Succeeded.Should().BeTrue();
        var adv = await service.IssueAdvanceAsync(new IssueTeacherAdvanceRequest(
            teacherB.Id, 4_000_000m, new DateTime(2026, 11, 5, 4, 0, 0, DateTimeKind.Utc),
            "Ứng tiền giáo viên Hoàng Hà Chi", "adv-b-1"), default);
        adv.Succeeded.Should().BeTrue();

        var report = await service.GetWorkspaceAsync(new DateTime(2026, 11, 1), 3, 100, 1, 0, default);
        report.Succeeded.Should().BeTrue();
        var histories = report.Value!.TeacherPaymentHistories;
        histories.Should().HaveCount(2);

        var payRow = histories.Single(x => x.EmployeeId == teacherA.Id);
        payRow.BonusAmount.Should().Be(200m);
        payRow.DeductionAmount.Should().Be(100m);
        payRow.GrossEarnedAmount.Should().Be(1_000m);
        payRow.CashAmount.Should().Be(1_100m);

        var advRow = histories.Single(x => x.EmployeeId == teacherB.Id);
        advRow.PaymentMethod.Should().Be("Advance");
        advRow.SettlementStatusAfter.Should().Be("advance");
        advRow.ReceiptCode.Should().StartWith("TU-");
        advRow.CashAmount.Should().Be(4_000_000m);
    }

    [Fact]
    public async Task SourcePaidTeacherCostCannotBePaidAgain()
    {
        await using var db = NewDb();
        var (company, employee, snapshot) = await SeedTeacher(db);
        snapshot.PaymentStatus = "paid";
        await db.SaveChangesAsync();
        var service = Service(db, company.Id);
        (await service.GetTeacherCostsAsync(default)).Value!.Single().UnpaidEarned.Should().Be(0);
        (await service.PayTeacherAsync(new(employee.Id, 1000, IdempotencyKey: "duplicate-source"), default)).Succeeded.Should().BeFalse();
        (await db.FinanceTransactions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AdvanceReturnRetriesDoNotCreateExtraIncome()
    {
        await using var db = NewDb();
        var (company, employee, _) = await SeedTeacher(db);
        (await db.CscaTeacherCostSnapshots.SingleAsync()).AccruedAmount = 0;
        await db.SaveChangesAsync();
        var service = Service(db, company.Id);
        await service.IssueAdvanceAsync(new(employee.Id, 500, IdempotencyKey: "advance"), default);
        var advance = await db.TeacherAdvances.SingleAsync();
        var request = new ReturnTeacherAdvanceRequest(500, IdempotencyKey: "return");
        (await service.ReturnAdvanceAsync(advance.Id, request, default)).Succeeded.Should().BeTrue();
        (await service.ReturnAdvanceAsync(advance.Id, request, default)).Succeeded.Should().BeTrue();
        (await db.FinanceTransactions.CountAsync()).Should().Be(2);
        (await db.TeacherAdvanceReturns.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task MonthlyPlansMaterializeBoundedDates_AndSettlementPostsOnlyOnce()
    {
        await using var db = NewDb();
        var company = new Company { Name = "Company", Code = "A" }; db.Companies.Add(company); await db.SaveChangesAsync();
        var service = Service(db, company.Id);
        var request = new CreatePlannedCashMovementRequest(new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc), "Expense", 100, "Rent", Recurrence: "Monthly", IdempotencyKey: "rent", RecurrenceCount: 3);
        var created = await service.CreatePlannedMovementAsync(request, default);
        (await service.CreatePlannedMovementAsync(request, default)).Succeeded.Should().BeTrue();
        var rows = await db.PlannedCashMovements.OrderBy(x => x.PlannedDate).ToListAsync();
        rows.Select(x => x.PlannedDate.Day).Should().Equal(31, 28, 31);
        (await service.SettlePlannedMovementAsync(created.Value!.Id, default)).Succeeded.Should().BeTrue();
        (await service.SettlePlannedMovementAsync(created.Value.Id, default)).Succeeded.Should().BeTrue();
        (await db.FinanceTransactions.CountAsync()).Should().Be(1);
        (await service.CancelPlannedMovementAsync(created.Value.Id, default)).Succeeded.Should().BeFalse();
        (await service.CancelPlannedMovementAsync(rows[1].Id, default)).Succeeded.Should().BeTrue();
        (await service.SettlePlannedMovementAsync(rows[1].Id, default)).Succeeded.Should().BeFalse();
        (await service.CreatePlannedMovementAsync(request with { RecurrenceCount = 25, IdempotencyKey = "too-many" }, default)).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task CrossTenantAndBusinessUnitReferencesAreRejected()
    {
        await using var db = NewDb();
        var (company, student) = await SeedStudent(db);
        var (other, employee, _) = await SeedTeacher(db);
        var unitA = new BusinessUnit { CompanyId = company.Id, Code = "A", Name = "A" };
        var unitB = new BusinessUnit { CompanyId = company.Id, Code = "B", Name = "B" };
        db.AddRange(unitA, unitB); student.Class.BusinessUnitId = unitB.Id; await db.SaveChangesAsync();
        var service = Service(db, company.Id, unitA.Id);
        (await service.GetReceivablesAsync(default)).Value.Should().BeEmpty();
        (await service.RecordReceiptAsync(student.Id, new(1, IdempotencyKey: "cross-unit"), default)).Succeeded.Should().BeFalse();
        (await service.IssueAdvanceAsync(new(employee.Id, 1, IdempotencyKey: "cross-company"), default)).Succeeded.Should().BeFalse();
        (await service.CreatePlannedMovementAsync(new(DateTime.UtcNow, "Income", 1, "Wrong BU", IdempotencyKey: "cross-plan", BusinessUnitId: unitB.Id), default)).Succeeded.Should().BeFalse();
        (await db.FinanceTransactions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task PayTeacher_SupportsSingleClassAndMultiClassBatchAllocations_AndPreservesPaidSnapshots()
    {
        await using var db = NewDb();
        var company = new Company { Name = "MOLY", Code = "MOLY" };
        var employee = new Employee { CompanyId = company.Id, EmployeeCode = "GV-01", FullName = "Lê Bá Quang Sang" };
        var sClass1 = new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id, Employee = employee, TeacherName = employee.FullName,
            ClassLmsId = 101, ClassTitle = "Toán 01/2027 Lớp 01", SourceKey = "s-101",
            AccruedAmount = 4_000_000m, ProjectedAmount = 4_000_000m, IsCompleted = true,
            PaymentStatus = "pending", StartTime = DateTime.UtcNow.AddDays(-10)
        };
        var sClass2 = new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id, Employee = employee, TeacherName = employee.FullName,
            ClassLmsId = 202, ClassTitle = "Lớp học thử toán CSCA", SourceKey = "s-202",
            AccruedAmount = 2_000_000m, ProjectedAmount = 2_000_000m, IsCompleted = true,
            PaymentStatus = "pending", StartTime = DateTime.UtcNow.AddDays(-5)
        };
        var sClass3 = new CscaTeacherCostSnapshot
        {
            CompanyId = company.Id, Employee = employee, TeacherName = employee.FullName,
            ClassLmsId = 303, ClassTitle = "Luyện đề cấp tốc", SourceKey = "s-303",
            AccruedAmount = 3_000_000m, ProjectedAmount = 3_000_000m, IsCompleted = true,
            PaymentStatus = "pending", StartTime = DateTime.UtcNow.AddDays(-2)
        };
        db.AddRange(company, employee, sClass1, sClass2, sClass3);
        await db.SaveChangesAsync();

        var service = Service(db, company.Id);

        // Overpaying a single targeted class must be rejected even though total teacher unpaid is higher.
        var overpay = await service.PayTeacherAsync(
            new PayTeacherRequest(employee.Id, 2_500_000m, IdempotencyKey: "overpay-202", TargetClassLmsIds: [202L]),
            default);
        overpay.Succeeded.Should().BeFalse();

        // Pay ONLY class 202 (even though class 101 is chronologically earlier).
        var paySingle = await service.PayTeacherAsync(
            new PayTeacherRequest(employee.Id, 2_000_000m, IdempotencyKey: "pay-202", TargetClassLmsIds: [202L]),
            default);
        paySingle.Succeeded.Should().BeTrue();
        paySingle.Value!.SettledAmount.Should().Be(2_000_000m);
        paySingle.Value.UnpaidEarned.Should().Be(7_000_000m);

        var wsAfterSingle = await service.GetWorkspaceAsync(DateTime.Today, 3, 85, 1, 0, default);
        wsAfterSingle.Succeeded.Should().BeTrue();
        wsAfterSingle.Value!.TeacherSessionDetails.Single(x => x.ClassLmsId == 202).AllocatedAmount.Should().Be(2_000_000m);
        wsAfterSingle.Value.TeacherSessionDetails.Single(x => x.ClassLmsId == 202).PaymentStatus.Should().Be("paid");
        wsAfterSingle.Value.TeacherSessionDetails.Single(x => x.ClassLmsId == 101).AllocatedAmount.Should().Be(0m);
        wsAfterSingle.Value.TeacherSessionDetails.Single(x => x.ClassLmsId == 101).PaymentStatus.Should().Be("pending");

        // Saving a payroll edit (including session time override) must update time & preserve class 202's paid status.
        var newStart = new DateTime(2027, 1, 15, 12, 30, 0, DateTimeKind.Utc);
        var newEnd = new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc);
        var editRes = await service.UpdateTeacherPayrollFullAsync(
            employee.Id,
            new UpdateTeacherPayrollFullRequest(
                SettlementNotes: "Đã thanh toán lớp học thử",
                SessionOverrides: [new UpdateTeacherSessionSalaryRequest(sClass1.Id, 0, DurationHours: 2.5m, HourlyRateOverride: 1_600_000m, IsPayable: true, IsCompletedOverride: true, StartTimeUtc: newStart, EndTimeUtc: newEnd)]),
            default);
        editRes.Succeeded.Should().BeTrue();
        (await db.CscaTeacherCostSnapshots.AsNoTracking().SingleAsync(x => x.ClassLmsId == 202)).PaymentStatus.Should().Be("paid");
        var editedClass1 = await db.CscaTeacherCostSnapshots.AsNoTracking().SingleAsync(x => x.ClassLmsId == 101);
        editedClass1.StartTime.Should().Be(newStart);
        editedClass1.EndTime.Should().Be(newEnd);
        editedClass1.DurationHours.Should().Be(2.5m);

        // Pay classes 101 + 303 together in ONE batch payout.
        var payBatch = await service.PayTeacherAsync(
            new PayTeacherRequest(employee.Id, 7_000_000m, IdempotencyKey: "pay-101-303", TargetClassLmsIds: [101L, 303L]),
            default);
        payBatch.Succeeded.Should().BeTrue();
        payBatch.Value!.UnpaidEarned.Should().Be(0m);
        payBatch.Value.PaymentStatus.Should().Be("paid");
        (await db.CscaTeacherCostSnapshots.AsNoTracking().Where(x => x.EmployeeId == employee.Id).AllAsync(x => x.PaymentStatus == "paid")).Should().BeTrue();
    }

    [Fact]
    public async Task UpdateTeacherPayrollFull_SupportsAddingManualSessions_AndDeletingManualOrLmsSessions()
    {
        await using var db = NewDb();
        var (company, employee, lmsSnapshot) = await SeedTeacher(db);
        lmsSnapshot.ClassLmsId = 101;
        lmsSnapshot.ClassTitle = "Toán 01/2027 Lớp 01";
        lmsSnapshot.DurationHours = 2m;
        lmsSnapshot.EffectiveHourlyRate = 200_000m;
        lmsSnapshot.AccruedAmount = 400_000m;
        lmsSnapshot.ProjectedAmount = 400_000m;
        await db.SaveChangesAsync();

        var service = Service(db, company.Id);

        // 1. Add a manual extra teaching session
        var manualStart = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);
        var manualEnd = new DateTime(2026, 12, 10, 15, 30, 0, DateTimeKind.Utc);
        var addRes = await service.UpdateTeacherPayrollFullAsync(
            employee.Id,
            new UpdateTeacherPayrollFullRequest(
                AddedSessions:
                [
                    new AddTeacherManualSessionRequest(
                        ClassLmsId: 101,
                        ClassTitle: "Toán 01/2027 Lớp 01",
                        CourseTitle: "Khóa Toán CSCA",
                        SessionTitle: "Dạy bù ôn thi",
                        TeachingRole: "lead",
                        StartTimeUtc: manualStart,
                        EndTimeUtc: manualEnd,
                        DurationHours: 2.5m,
                        HourlyRate: 200_000m,
                        CustomAmount: null,
                        IsPayable: true,
                        Note: "Thêm thủ công")
                ]),
            default);
        addRes.Succeeded.Should().BeTrue();
        addRes.Value!.Teacher.EarnedAmount.Should().Be(900_000m);

        var manualSnapshot = await db.CscaTeacherCostSnapshots.AsNoTracking()
            .SingleAsync(x => x.EmployeeId == employee.Id && x.SourceKey.StartsWith("manual:"));
        manualSnapshot.AccruedAmount.Should().Be(500_000m);
        manualSnapshot.IsCurrent.Should().BeTrue();

        // 2. Delete both the manual session (soft-deactivated) and the LMS session (cancelled + zero accrued)
        var deleteRes = await service.UpdateTeacherPayrollFullAsync(
            employee.Id,
            new UpdateTeacherPayrollFullRequest(
                SessionOverrides:
                [
                    new UpdateTeacherSessionSalaryRequest(manualSnapshot.Id, 0, Delete: true),
                    new UpdateTeacherSessionSalaryRequest(lmsSnapshot.Id, 0, Delete: true)
                ]),
            default);
        deleteRes.Succeeded.Should().BeTrue();
        deleteRes.Value!.Teacher.EarnedAmount.Should().Be(0m);

        var manualAfter = await db.CscaTeacherCostSnapshots.AsNoTracking().SingleAsync(x => x.Id == manualSnapshot.Id);
        manualAfter.IsCurrent.Should().BeFalse();
        manualAfter.Status.Should().Be("cancelled");

        var lmsAfter = await db.CscaTeacherCostSnapshots.AsNoTracking().SingleAsync(x => x.Id == lmsSnapshot.Id);
        lmsAfter.Status.Should().Be("cancelled");
        lmsAfter.IsPayable.Should().BeFalse();
        lmsAfter.AccruedAmount.Should().Be(0m);
    }

    private static ApplicationDbContext NewDb() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static FinanceWorkspaceService Service(ApplicationDbContext db, Guid company, Guid? unit = null)
    {
        var user = new Mock<ICurrentUserService>(); user.SetupGet(x => x.CompanyId).Returns(company); user.SetupGet(x => x.BusinessUnitId).Returns(unit);
        return new(db, user.Object);
    }

    private static async Task<(Company Company, CscaClassStudent Student)> SeedStudent(ApplicationDbContext db)
    {
        var company = new Company { Name = "School", Code = Guid.NewGuid().ToString("N") };
        var course = new Course { CompanyId = company.Id, Title = "Course", CourseSourceId = "course" };
        var cls = new CscaClass { CompanyId = company.Id, Course = course, Name = "Class", Code = "CLS", TuitionFee = 1000 };
        var student = new CscaClassStudent { Class = cls, StudentName = "Student", PaidAmount = 200, PaymentStatus = PaymentStatus.Partial };
        db.AddRange(company, course, cls, student); await db.SaveChangesAsync();
        return (company, student);
    }

    private static async Task<(Company Company, Employee Employee, CscaTeacherCostSnapshot Snapshot)> SeedTeacher(ApplicationDbContext db)
    {
        var company = new Company { Name = "School", Code = Guid.NewGuid().ToString("N") };
        var employee = new Employee { CompanyId = company.Id, EmployeeCode = "T", FullName = "Teacher" };
        var snapshot = new CscaTeacherCostSnapshot { CompanyId = company.Id, Employee = employee, TeacherName = employee.FullName, SourceKey = "teacher-session", AccruedAmount = 1000, ProjectedAmount = 1000, IsCompleted = true, StartTime = DateTime.UtcNow.AddDays(-1) };
        db.AddRange(company, employee, snapshot); await db.SaveChangesAsync();
        return (company, employee, snapshot);
    }
}
