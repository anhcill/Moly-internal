using InternalManagement.Application.Common.Exceptions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.MasterData.Services;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.UnitTests.Finance;

public sealed class MonthEndTests : IDisposable
{
    private readonly ApplicationDbContext db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Owner owner = new();
    private readonly AccountingAndApService accounting;
    private readonly MonthEndService service;
    private readonly DateTime date = new(2025, 3, 31, 16, 59, 59, DateTimeKind.Utc);
    private Guid Company => owner.CompanyId!.Value;

    private sealed class Owner : ICurrentUserService, IDateTimeProvider
    {
        public Guid? CompanyId { get; } = Guid.NewGuid();
        public Guid? UserId { get; } = Guid.NewGuid();
        public string Username => "owner";
        public Guid? BusinessUnitId { get; set; }
        public DateTime UtcNow => new(2025, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        public IReadOnlyList<string> Permissions => [];
        public string? Denied { get; set; }
        public bool HasPermission(string permission) => permission != Denied;
    }

    public MonthEndTests()
    {
        accounting = new(db, owner, []);
        service = new(db, owner, accounting, owner);
    }
    public void Dispose() => db.Dispose();

    [Fact]
    public async Task DeniesScopedUsersAndMissingPermissionsAndCurrentMonth()
    {
        owner.Denied = Permissions.PayrollViewAll;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ReviewAsync(2025, 3, default));
        owner.BusinessUnitId = Guid.NewGuid();
        owner.Denied = Permissions.UsersManage;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ReviewAsync(2025, 3, default));
        owner.BusinessUnitId = null;
        owner.Denied = Permissions.FinanceMonthClose;
        var view = await service.ReviewAsync(2025, 3, default);
        Assert.False(view.CanClose);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CloseAsync(2025, 3, new(view.Revision), default));
        owner.Denied = null;
        var current = await service.ReviewAsync(2025, 5, default);
        Assert.False(current.CanClose);
        await Assert.ThrowsAsync<FinancePostingException>(() => service.CloseAsync(2025, 5, new(current.Revision), default));
    }

    [Fact]
    public async Task DetectsIncompleteSourcesAndIsolatesTenants()
    {
        var order = new SalesOrder { CompanyId = Company, OrderNumber = "A", Status = SalesOrderStatus.Processing };
        db.SalesOrders.Add(order);
        db.OrderCostSnapshots.Add(new() { CompanyId = Company, SalesOrderId = order.Id, NetSalesAmount = 250, SnapshottedAt = date, CostStatus = CostStatus.Provisional });
        db.PayrollPeriods.Add(new() { CompanyId = Company, PaidAt = date, Status = PayrollStatus.Paid, TotalNetAmount = 300 });
        db.Payments.AddRange(new Payment { CompanyId = Company, PaidAt = date, Amount = 200 },
            new Payment { CompanyId = Guid.NewGuid(), PaidAt = date, Amount = 90 });
        db.SePayBankTransactions.Add(new() { CompanyId = Company, TransactionDateUtc = date, TransferAmount = 100 });
        await db.SaveChangesAsync();
        var view = await service.ReviewAsync(2025, 3, default);
        Assert.Equal(new[] { "bank", "cost", "order", "payment", "payroll" }, view.Issues.Select(i => i.Code));
        await Assert.ThrowsAsync<FinancePostingException>(() => service.CloseAsync(2025, 3, new(view.Revision), default));
        Assert.Empty(db.MonthlyClosings);
    }

    [Fact]
    public async Task DetectsStaleReviewRepairsJournalAndFreezesVietnameseMonth()
    {
        var before = await service.ReviewAsync(2025, 3, default);
        var tx = new FinanceTransaction { CompanyId = Company, Amount = 500, TransactionDate = date, TransactionType = TransactionType.Income };
        db.FinanceTransactions.Add(tx);
        await db.SaveChangesAsync();
        var view = await service.PostMissingAsync(2025, 3, tx.Id, default);
        Assert.Equal(500, view.Pnl.NetProfit);
        await Assert.ThrowsAsync<FinancePostingException>(() => service.CloseAsync(2025, 3, new(before.Revision), default));
        var closed = await service.CloseAsync(2025, 3, new(view.Revision), default);
        Assert.True(closed.Locked);
        Assert.True((await service.CloseAsync(2025, 3, new(view.Revision), default)).Locked);
        Assert.Single(db.MonthlyClosings);
        var correction = new MonthAdjustmentRequest(Guid.NewGuid(), new(2025, 4, 1), "642", "112", 55, "Chi phí bổ sung");
        await Assert.ThrowsAsync<ArgumentException>(() => service.AdjustAsync(2025, 3, correction with { PostingDate = new(2025,3,31) }, default));
        var posted = await service.AdjustAsync(2025, 3, correction, default);
        Assert.Equal(posted, await service.AdjustAsync(2025, 3, correction, default));
        Assert.Single((await service.ReviewAsync(2025, 3, default)).Adjustments);
        Assert.Equal(-55, (await accounting.GetPnlStatementAsync(2025, 4)).Value!.NetProfit);
        db.JournalLines.RemoveRange(db.JournalLines);
        await db.SaveChangesAsync(); // InMemory has no PostgreSQL guards. Prove report reads frozen data.
        Assert.Equal(500, (await accounting.GetPnlStatementAsync(2025, 3)).Value!.NetProfit);
    }

    [Fact]
    public async Task PaidPayrollMapsOneSlipOnceWithoutCreatingMoreCash()
    {
        var person = new Employee { CompanyId = Company, FullName = "Lan" };
        var slip = new Payslip { Employee = person, NetSalary = 700 };
        var period = new PayrollPeriod { CompanyId = Company, PaidAt = date, Status = PayrollStatus.Paid,
            TotalNetAmount = 700, Payslips = { slip } };
        db.PayrollPeriods.Add(period);
        var registry = new BusinessDocumentRegistry(db);
        var doc = await registry.RegisterAsync(new BusinessDocumentRegistration(Company, null, BusinessDocumentType.PayrollPeriod,
            nameof(PayrollPeriod), period.Id, "PAY-1", 700, date), default);
        period.BusinessDocumentId = doc.Id;
        await db.SaveChangesAsync();
        var bridge = new FinancePostingService(db, registry, accountingService: accounting);
        var posting = await bridge.PostAsync(new FinancePostingRequest(Company, null, TransactionType.Expense,
            700, date, nameof(PayrollPeriod), period.Id, "Lương", doc.Id), default);
        period.DisbursementTransactionId = posting.FinanceTransactionId;
        var target = new ProductionOrder { CompanyId = Company, OrderNumber = "SX01",
            Product = new Product { CompanyId = Company, Code = "SP01", Name = "Áo" } };
        db.ProductionOrders.Add(target);
        await db.SaveChangesAsync();
        var view = await service.ReviewAsync(2025, 3, default);
        Assert.Empty(view.Issues);
        Assert.Equal(700, view.PayrollToRecognize);
        Assert.Equal(slip.Id, view.Disbursements.Single().Lines.Single().PayslipId);
        Assert.Contains(view.Targets, t => t.TargetId == target.Id && t.CostCenter == "Production");
        var assign = new CostAssignment(slip.Id, "Production", target.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CloseAsync(2025, 3, new(view.Revision, [assign, assign]), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CloseAsync(2025, 3, new(view.Revision,
            [assign with { TargetId = Guid.NewGuid() }]), default));
        var closed = await service.CloseAsync(2025, 3, new(view.Revision, [assign], true), default);
        Assert.Equal(target.Id, closed.Disbursements.Single().Lines.Single().TargetId);
        Assert.Equal(700, closed.Pnl.OperatingExpenses);
        Assert.Single(db.FinanceTransactions);
        Assert.Equal(2, db.JournalEntries.Count());
    }
}
