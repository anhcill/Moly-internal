using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Security;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Integration;
using InternalManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.UnitTests.Integration;

public sealed class SyncOperationsTests
{
    private sealed class Owner(Guid id) : ICurrentUserService, IDateTimeProvider
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public Guid? CompanyId => id;
        public Guid? UserId => null;
        public string Username => "owner";
        public Guid? BusinessUnitId { get; set; }
        public IReadOnlyList<string> Permissions => [];
        public bool HasPermission(string code) => code != InternalManagement.Application.Common.Security.Permissions.UsersManage;
    }

    private static ApplicationDbContext Create() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Report_UsesTenantReceiptsAndDoesNotRepostPayments()
    {
        await using var db = Create();
        var company = new Company { Code = "MOLI", Name = "Test" };
        var owner = new Owner(company.Id);
        db.Companies.Add(company);
        var payment = new Payment { CompanyId = company.Id, Status = PaymentStatus.Paid, Amount = 250 };
        db.Payments.AddRange(payment, new Payment { CompanyId = Guid.NewGuid(), Amount = 150 });
        var tx = new FinanceTransaction { CompanyId = company.Id, Amount = 200, TransactionType = TransactionType.Income,
            ReferenceType = "Payment", ReferenceId = payment.Id };
        db.FinanceTransactions.Add(tx);
        FinanceReportQueue.Stage(db, tx);
        Assert.False(await db.IntegrationOutboxes.AnyAsync());
        await db.SaveChangesAsync();
        var reports = new SyncOperationsService(db, owner, owner);
        var pending = await reports.GetAsync(default);
        Assert.Equal(1, pending.Reviewed);
        Assert.Equal(1, pending.Pending);
        Assert.Equal(50, pending.Rows.Single().Expected - pending.Rows.Single().Recorded);
        var queue = new FinanceReportQueue(db, owner);
        Assert.Equal(1, await queue.ProcessAsync(default));
        Assert.Equal(0, await queue.ProcessAsync(default));
        var evt = await db.IntegrationOutboxes.SingleAsync();
        evt.Status = IntegrationStatus.Pending;
        await db.SaveChangesAsync();
        Assert.Equal(1, await queue.ProcessAsync(default));
        Assert.Single(db.IntegrationInboxes);
        Assert.Single(db.FinanceTransactions);
        Assert.Equal(1, (await reports.GetAsync(default)).ReportsProcessed);
        owner.BusinessUnitId = Guid.NewGuid();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reports.GetAsync(default));
    }

    [Fact]
    public async Task Retention_LeavesUnresolvedAndLmsPayloadsAlone()
    {
        await using var db = Create();
        var old = DateTime.UtcNow.AddDays(-91);
        db.IntegrationDeadLetters.Add(new() { SourceSystem = "CSCA_MOLI_STUDIO", EntityType = "Payments",
            PayloadJson = "sensitive", ResolvedAt = old, Resolved = true });
        db.IntegrationDeadLetters.Add(new() { SourceSystem = "CSCA_MOLI_STUDIO", EntityType = "Payments",
            PayloadJson = "active", CreatedAt = old });
        db.IntegrationDeadLetters.Add(new() { SourceSystem = "CSCA_COURSE_LMS", EntityType = "Account",
            PayloadJson = "lms", ResolvedAt = old, Resolved = true });
        await db.SaveChangesAsync();
        await new FinanceReportQueue(db, new Owner(Guid.NewGuid())).TrimAsync(default);
        var values = await db.IntegrationDeadLetters.Select(x => x.PayloadJson).ToListAsync();
        Assert.Contains("{}", values);
        Assert.Contains("active", values);
        Assert.Contains("lms", values);
    }
}
