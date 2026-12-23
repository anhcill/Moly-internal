using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Security;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Integration;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;

namespace InternalManagement.UnitTests.Dashboard;

public sealed class DashboardSummaryServiceTests
{
    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 18, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public async Task Forecast_UsesVietnamCutoff_ApprovedSalary_AndNoDoubleCounting()
    {
        await using var db = CreateDb();
        var company = Guid.NewGuid();
        var start = new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc);
        var payDate = new DateOnly(2026, 12, 25);
        var cls = new CscaClass { CompanyId = company, TuitionFee = 8_000_000 };
        var salary = new PayrollPeriod { CompanyId = company, Status = PayrollStatus.Approved, TotalNetAmount = 25_000_000 };
        db.AddRange(cls, salary, new CashAccount { CompanyId = company, CurrentBalance = 20_000_000 },
            new CashAccount { CompanyId = Guid.NewGuid(), CurrentBalance = 777 },
            new CscaClassStudent { Class = cls, ClassId = cls.Id, DebtDueDate = start.AddDays(1) },
            new CscaClassStudent { Class = cls, ClassId = cls.Id, PaidAmount = 8_000_000, DebtDueDate = start },
            new CscaClassStudent { Class = cls, ClassId = cls.Id },
            new CscaClassStudent { Class = cls, ClassId = cls.Id, DebtDueDate = start.AddTicks(-1) },
            new PlannedCashMovement { CompanyId = company, PlannedDate = start.AddDays(30), Amount = 1, TransactionType = TransactionType.Income },
            new PlannedCashMovement { CompanyId = company, PlannedDate = start, Amount = 1, Status = "Settled", TransactionType = TransactionType.Expense });
        await db.SaveChangesAsync();
        DashboardSummaryService Service(ICurrentUserService user) => new(db, user,
            Mock.Of<InternalManagement.Application.Features.Finance.Services.IFinanceLedgerService>(),
            Mock.Of<InternalManagement.Application.Features.Integration.Interfaces.IDeadLetterService>(), new TestClock());
        var service = Service(MockUser(company));
        var original = (await service.ForecastAsync(new())).Value!;
        original.Unscheduled.Should().HaveCount(3);
        original.Days.First().Date.Should().Be(new DateOnly(2026, 12, 20));
        original.Days.Last().Expected.Should().Be(28_000_000);
        var scenario = (await service.ForecastAsync(new(Threshold: 4_000_000, PayrollDate: payDate))).Value!;
        scenario.Days.Should().HaveCount(30);
        scenario.Days.Last().Conservative.Should().Be(-5_000_000);
        scenario.Days.Last().Expected.Should().Be(3_000_000);
        scenario.FirstBelow.Should().Be(payDate);
        scenario.ConservativeBelow.Should().Be(payDate);
        (await service.ForecastAsync(new(Threshold: 3_000_000, PayrollDate: payDate))).Value!.FirstBelow.Should().BeNull();
        (await service.ForecastAsync(new("education"))).Value!.Days.First().Expected.Should().BeNull();
        (await service.ForecastAsync(new("fashion", OpeningBalance: 500))).Value!.Days.Last().Expected.Should().Be(500);
        (await Service(MockUser(company, null, [])).ForecastAsync(new())).Succeeded.Should().BeFalse();
        salary.Status = PayrollStatus.Paid;
        await db.SaveChangesAsync();
        (await service.ForecastAsync(new(PayrollDate: payDate))).Value!.Days.Last().Expected.Should().Be(28_000_000);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("education")]
    public async Task Today_SkipsUndatedLessonsAndKeepsValidVietnamTime(string scope)
    {
        await using var db = CreateDb();
        var company = Guid.NewGuid();
        var unit = new BusinessUnit { CompanyId = company, Code = "CSCA", Name = "CSCA" };
        var cls = new CscaClass { CompanyId = company, BusinessUnitId = unit.Id, Name = "Test", Code = "C1" };
        CscaLessonSession Lesson(DateOnly date, TimeSpan start) => new()
        {
            Class = cls, ClassId = cls.Id, LessonDate = date, StartTime = start, EndTime = start.Add(TimeSpan.FromMinutes(30))
        };
        var day = new DateOnly(2026, 12, 20);
        var valid = Lesson(day, TimeSpan.Zero);
        db.AddRange(unit, cls, new CscaClassStudent { Class = cls, ClassId = cls.Id },
            Lesson(default, TimeSpan.Zero), Lesson(day.AddDays(-1), TimeSpan.FromDays(-1)),
            Lesson(day.AddDays(-1), TimeSpan.FromHours(24)), Lesson(day, TimeSpan.FromHours(8)), valid);
        await db.SaveChangesAsync();

        var service = new DashboardSummaryService(db, MockUser(company), null!, null!, new TestClock());
        var result = await service.GetTodayAsync(scope);

        var row = result.Value!.Groups.Single(g => g.Key == "lessons").Rows.Should().ContainSingle().Subject;
        row.Id.Should().Be(valid.Id);
        row.AtUtc.Should().Be(new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc));
        row.AtUtc!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Today_UsesVietnamDay_NetPayments_AndScopedPermissions()
    {
        await using var db = CreateDb();
        var company = Guid.NewGuid();
        var edu = new BusinessUnit { CompanyId = company, Code = "CSCA", Name = "Education", IsActive = true };
        var fashion = new BusinessUnit { CompanyId = company, Code = "FASHION", Name = "Fashion", IsActive = true };
        var start = new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc);
        var cls = new CscaClass { CompanyId = company, BusinessUnitId = edu.Id, TuitionFee = 500_000 };
        var student = new CscaClassStudent { Class = cls, ClassId = cls.Id, StudentName = "A" };
        db.AddRange(edu, fashion, cls, student,
            new StudentReceivable { CompanyId = company, StudentId = student.Id, ClassId = cls.Id,
                DueAmount = 500_000, PaidAmount = 400_000, RefundedAmount = 50_000, DueDate = start.AddMinutes(-1) },
            new CscaClassStudent { ClassId = cls.Id, Class = cls, DebtDueDate = start, DiscountAmount = 100_000 },
            new CscaClassStudent { ClassId = cls.Id, Class = cls, DebtDueDate = start.AddDays(7) },
            new CscaClassStudent { ClassId = cls.Id, Class = cls, PaidAmount = 10_000 },
            new PayrollPeriod { CompanyId = company, BusinessUnitId = fashion.Id, Status = PayrollStatus.Approved, TotalNetAmount = 800_000 },
            new PayrollPeriod { CompanyId = company, BusinessUnitId = edu.Id, Status = PayrollStatus.Reviewing },
            new CashAccount { CompanyId = company, CurrentBalance = 5_000_000 },
            new SePayBankTransaction { CompanyId = company, TransferAmount = 200_000, TransactionDateUtc = start, MatchedEntityId = Guid.NewGuid() });
        foreach (var offset in new[] { -1, 0, 61 })
            db.FinanceTransactions.Add(new FinanceTransaction { CompanyId = company, BusinessUnitId = edu.Id,
                TransactionType = TransactionType.Income, TransactionDate = start.AddMinutes(offset), Amount = 200_000 });
        db.FinanceTransactions.AddRange(
            new FinanceTransaction { CompanyId = company, BusinessUnitId = fashion.Id, TransactionDate = start, Amount = 20_000, TransactionType = TransactionType.Expense },
            new FinanceTransaction { CompanyId = company, BusinessUnitId = edu.Id, TransactionDate = start, Amount = 30_000, TransactionType = TransactionType.Expense, ReferenceType = "InternalTransfer" },
            new FinanceTransaction { CompanyId = Guid.NewGuid(), TransactionDate = start, Amount = 1, TransactionType = TransactionType.Income });
        await db.SaveChangesAsync();
        DashboardSummaryService Service(ICurrentUserService user) => new(db, user,
            Mock.Of<InternalManagement.Application.Features.Finance.Services.IFinanceLedgerService>(),
            Mock.Of<InternalManagement.Application.Features.Integration.Interfaces.IDeadLetterService>(), new TestClock());
        var service = Service(MockUser(company));
        var all = (await service.GetTodayAsync("company")).Value!.Groups.ToDictionary(g => g.Key);
        all["net"].Total.Should().Be(180_000);
        all["balance"].Total.Should().Be(5_000_000);
        all["bank"].Rows.Should().BeEmpty();
        all["overdue"].Total.Should().Be(150_000);
        all["due"].Total.Should().Be(400_000);
        all["undated"].Total.Should().Be(490_000);
        all["salary"].Total.Should().Be(800_000);
        all["review"].Count.Should().Be(1);
        var education = (await service.GetTodayAsync("education")).Value!.Groups.ToDictionary(g => g.Key);
        education.Should().NotContainKey("balance");
        education["net"].Total.Should().Be(200_000);
        education["salary"].Rows.Should().BeEmpty();
        var restricted = Service(MockUser(company, edu.Id, [Permissions.PayrollViewAll]));
        var groups = (await restricted.GetTodayAsync("fashion")).Value!.Groups;
        groups.Should().HaveCount(2);
        groups.SelectMany(g => g.Rows).Should().BeEmpty();
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase("DashboardSummaryTest_" + Guid.NewGuid())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static ICurrentUserService MockUser(
        Guid companyId,
        Guid? businessUnitId = null,
        IEnumerable<string>? permissions = null)
    {
        var granted = new HashSet<string>(permissions ?? Permissions.All, StringComparer.OrdinalIgnoreCase);
        var mock = new Mock<ICurrentUserService>();
        mock.Setup(x => x.CompanyId).Returns(companyId);
        mock.Setup(x => x.BusinessUnitId).Returns(businessUnitId);
        mock.Setup(x => x.Username).Returns("tester");
        mock.Setup(x => x.HasPermission(It.IsAny<string>()))
            .Returns((string p) => granted.Contains(p));
        return mock.Object;
    }

    private static DashboardSummaryService CreateService(ApplicationDbContext db, ICurrentUserService currentUser)
    {
        var ledger = new FinanceLedgerService(db, NullLogger<FinanceLedgerService>.Instance, currentUser);
        var deadLetters = new DeadLetterService(db, currentUser, NullLogger<DeadLetterService>.Instance);
        return new DashboardSummaryService(db, currentUser, ledger, deadLetters);
    }

    [Fact]
    public async Task GetSummaryAsync_CompanyScope_ShouldAggregateAllDomainsAndVnUtc7Months()
    {
        await using var db = CreateDb();
        var activeYear = DateTime.UtcNow.AddHours(7).Year;
        var vnToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).Date);

        var company = new Company { Code = "MOLI", Name = "MOLI Group" };
        var otherCompany = new Company { Code = "OTHER", Name = "Other Co" };
        var buCsca = new BusinessUnit { CompanyId = company.Id, Code = "CSCA", Name = "MOLI CSCA" };
        var buFashion = new BusinessUnit { CompanyId = company.Id, Code = "FASHION", Name = "MOLI Fashion" };
        var otherBuFashion = new BusinessUnit { CompanyId = otherCompany.Id, Code = "FASHION", Name = "Other Fashion" };
        db.AddRange(company, otherCompany, buCsca, buFashion, otherBuFashion);

        // Finance transactions testing UTC+7 month boundaries:
        // Dec 31 18:00 UTC of (activeYear - 1) == Jan 1 01:00 VN of activeYear -> Month 1!
        var janBoundaryUtc = new DateTime(activeYear - 1, 12, 31, 18, 0, 0, DateTimeKind.Utc);
        // Jan 31 18:00 UTC of activeYear == Feb 1 01:00 VN of activeYear -> Month 2!
        var febBoundaryUtc = new DateTime(activeYear, 1, 31, 18, 0, 0, DateTimeKind.Utc);
        var nowUtc = DateTime.UtcNow;

        db.FinanceTransactions.AddRange(
            new FinanceTransaction
            {
                CompanyId = company.Id,
                BusinessUnitId = buCsca.Id,
                TransactionType = TransactionType.Income,
                Amount = 5_000_000m,
                TransactionDate = janBoundaryUtc,
                Description = "Thu đầu năm VN"
            },
            new FinanceTransaction
            {
                CompanyId = company.Id,
                BusinessUnitId = buFashion.Id,
                TransactionType = TransactionType.Expense,
                Amount = 1_200_000m,
                TransactionDate = febBoundaryUtc <= nowUtc ? febBoundaryUtc : janBoundaryUtc,
                Description = "Chi vận hành"
            },
            // Foreign tenant must NOT be counted
            new FinanceTransaction
            {
                CompanyId = otherCompany.Id,
                BusinessUnitId = otherBuFashion.Id,
                TransactionType = TransactionType.Income,
                Amount = 99_000_000m,
                TransactionDate = janBoundaryUtc,
                Description = "Tenant khác"
            });

        // Sync runs & Dead letters
        db.IntegrationRuns.AddRange(
            new IntegrationRun
            {
                SourceSystem = "LMS",
                EntityType = "Classes",
                Status = IntegrationStatus.Success,
                RecordsWritten = 12,
                RecordsFailed = 0,
                StartedAt = nowUtc.AddMinutes(-5)
            },
            new IntegrationRun
            {
                SourceSystem = "LMS",
                EntityType = "Students",
                Status = IntegrationStatus.Failed,
                RecordsWritten = 8,
                RecordsFailed = 2,
                StartedAt = nowUtc.AddMinutes(-20)
            });

        db.IntegrationDeadLetters.AddRange(
            new IntegrationDeadLetter
            {
                SourceSystem = "LMS",
                EntityType = "Students",
                SourceId = "err-1",
                ErrorCode = "BAD_DATA",
                ErrorMessage = "Missing email",
                Resolved = false
            },
            new IntegrationDeadLetter
            {
                SourceSystem = "LMS",
                EntityType = "Students",
                SourceId = "ok-1",
                ErrorCode = "FIXED",
                ErrorMessage = "Already resolved",
                Resolved = true
            });

        // Employees & Attendance
        var empEduActive = new Employee
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            EmployeeCode = "NV01",
            FullName = "GV An",
            Status = "Active"
        };
        var empFashionInactive = new Employee
        {
            CompanyId = company.Id,
            BusinessUnitId = buFashion.Id,
            EmployeeCode = "NV02",
            FullName = "NV Bình",
            Status = "Resigned"
        };
        var empDeleted = new Employee
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            EmployeeCode = "NV03",
            FullName = "Deleted",
            Status = "Active",
            IsDeleted = true
        };
        var empForeign = new Employee
        {
            CompanyId = otherCompany.Id,
            BusinessUnitId = otherBuFashion.Id,
            EmployeeCode = "FN01",
            FullName = "Foreign",
            Status = "Active"
        };
        db.Employees.AddRange(empEduActive, empFashionInactive, empDeleted, empForeign);

        db.AttendanceRecords.AddRange(
            new AttendanceRecord
            {
                CompanyId = company.Id,
                BusinessUnitId = buCsca.Id,
                EmployeeId = empEduActive.Id,
                Date = vnToday,
                Status = "Present",
                WorkHours = 8m
            },
            new AttendanceRecord
            {
                CompanyId = company.Id,
                BusinessUnitId = buFashion.Id,
                EmployeeId = empFashionInactive.Id,
                Date = vnToday,
                Status = "Late",
                WorkHours = 7.5m
            });

        // Education: Courses, Questions, Customers, CSCA Classes
        var courseMath = new Course
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            Title = "CSCA Toán",
            CourseSourceId = "c-math",
            Status = "Published"
        };
        var deletedCourse = new Course
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            Title = "Deleted",
            CourseSourceId = "c-del",
            IsDeleted = true
        };
        var bank = new QuestionBank { CompanyId = company.Id, Name = "Main Bank" };
        var question = new Question { QuestionBankId = bank.Id, DifficultyLevel = "Medium" };
        var customer = new EdTechCustomer
        {
            CompanyId = company.Id,
            FullName = "HV 1",
            Email = "hv1@test.local"
        };
        var liveClass = new CscaClass
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            CourseId = courseMath.Id,
            Code = "TOAN-01",
            Name = "Lớp Toán 01",
            TuitionFee = 2_000_000m,
            IsTrial = false
        };
        var trialClass = new CscaClass
        {
            CompanyId = company.Id,
            BusinessUnitId = buCsca.Id,
            CourseId = courseMath.Id,
            Code = "TRIAL-01",
            Name = "Lớp Học Thử",
            TuitionFee = 2_000_000m,
            IsTrial = true
        };
        db.AddRange(courseMath, deletedCourse, bank, question, customer, liveClass, trialClass);

        db.CscaClassStudents.AddRange(
            new CscaClassStudent
            {
                ClassId = liveClass.Id,
                StudentName = "S1",
                DiscountAmount = 200_000m,
                PaidAmount = 1_000_000m // Expected 1.8M -> Debt 800k
            },
            new CscaClassStudent
            {
                ClassId = liveClass.Id,
                StudentName = "S2",
                DiscountAmount = 0m,
                PaidAmount = 2_000_000m // Expected 2.0M -> Debt 0
            },
            new CscaClassStudent
            {
                ClassId = trialClass.Id,
                StudentName = "Trial S1",
                DiscountAmount = 0m,
                PaidAmount = 0m // Trial class -> Debt must be 0!
            });

        // Fashion: Products, Variants, Inventory, Orders
        var warehouse = new Warehouse { CompanyId = company.Id, Code = "WH1", Name = "Kho chính" };
        var product = new Product
        {
            CompanyId = company.Id,
            BusinessUnitId = buFashion.Id,
            Code = "TEE-01",
            Name = "Áo Thun Basic",
            IsActive = true
        };
        var deletedProduct = new Product
        {
            CompanyId = company.Id,
            BusinessUnitId = buFashion.Id,
            Code = "TEE-DEL",
            Name = "Deleted",
            IsDeleted = true
        };
        var foreignProduct = new Product
        {
            CompanyId = otherCompany.Id,
            BusinessUnitId = otherBuFashion.Id,
            Code = "EXT-01",
            Name = "Foreign Product"
        };
        var skuInStock = new ProductVariant
        {
            ProductId = product.Id,
            Sku = "TEE-BLK-M",
            IsActive = true
        };
        var skuOutOfStock = new ProductVariant
        {
            ProductId = product.Id,
            Sku = "TEE-WHT-L",
            IsActive = true
        };
        var balance = new InventoryBalance
        {
            CompanyId = company.Id,
            BusinessUnitId = buFashion.Id,
            WarehouseId = warehouse.Id,
            ProductVariantId = skuInStock.Id,
            OnHandQuantity = 25
        };
        var order = new SalesOrder
        {
            CompanyId = company.Id,
            BusinessUnitId = buFashion.Id,
            OrderNumber = "SO-001",
            OrderDate = nowUtc,
            TotalAmount = 350_000m
        };
        db.AddRange(warehouse, product, deletedProduct, foreignProduct, skuInStock, skuOutOfStock, balance, order);
        await db.SaveChangesAsync();

        var service = CreateService(db, MockUser(company.Id));
        var result = await service.GetSummaryAsync("company", activeYear, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var dto = result.Value!;
        dto.Scope.Should().Be("company");
        dto.Year.Should().Be(activeYear);

        // Monthly UTC+7 cashflow check
        dto.MonthlyCashFlow.Should().HaveCount(12);
        dto.MonthlyCashFlow[0].MonthNumber.Should().Be(1);
        dto.MonthlyCashFlow[0].ActualInflow.Should().Be(5_000_000m);
        if (febBoundaryUtc <= nowUtc)
        {
            dto.MonthlyCashFlow[1].ActualOutflow.Should().Be(1_200_000m);
        }
        else
        {
            dto.MonthlyCashFlow[0].ActualOutflow.Should().Be(1_200_000m);
        }

        // Sync & Dead Letters
        dto.Sync.Should().NotBeNull();
        dto.Sync!.RecentRunCount.Should().Be(2);
        dto.Sync.LatestRunStatus.Should().Be("Success");
        dto.Sync.TotalRecordsWritten.Should().Be(20);
        dto.Sync.TotalRecordsFailed.Should().Be(2);
        dto.DeadLetters.Should().NotBeNull();
        dto.DeadLetters!.TotalCount.Should().Be(1);

        // People & Attendance
        dto.People.Should().Be(new InternalManagement.Application.Features.Dashboard.DTOs.DashboardPeopleSummaryDto(2, 1));
        dto.Attendance.Should().NotBeNull();
        dto.Attendance!.TotalRecords.Should().Be(2);
        dto.Attendance.PresentCount.Should().Be(1);
        dto.Attendance.LateCount.Should().Be(1);
        dto.Attendance.TotalWorkHours.Should().Be(15.5m);

        // Education
        dto.Education.Should().NotBeNull();
        dto.Education!.CoursesCount.Should().Be(1);
        dto.Education.QuestionsCount.Should().Be(1);
        dto.Education.CustomersCount.Should().Be(1);
        dto.Education.Classes.Should().NotBeNull();
        dto.Education.Classes!.TotalClasses.Should().Be(2);
        dto.Education.Classes.TotalStudents.Should().Be(3);
        dto.Education.Classes.TotalDebtAmount.Should().Be(800_000m);
        dto.Education.Classes.TopClassesByStudents.First().Label.Should().Be("Lớp Toán 01");
        dto.Education.Classes.StudentsByCourse.Single().Count.Should().Be(3);

        // Fashion
        dto.Fashion.Should().NotBeNull();
        dto.Fashion!.ProductsCount.Should().Be(1);
        dto.Fashion.OrdersCount.Should().Be(1);
        dto.Fashion.Inventory.Should().NotBeNull();
        dto.Fashion.Inventory!.ActiveSkuCount.Should().Be(2);
        dto.Fashion.Inventory.TotalOnHandStock.Should().Be(25);
        dto.Fashion.Inventory.OutOfStockSkuCount.Should().Be(1);
        dto.Fashion.Inventory.TopSkusByStock.First().Label.Should().Be("TEE-BLK-M");
        dto.Fashion.Inventory.StockByProduct.Single().Count.Should().Be(25);
    }

    [Fact]
    public async Task GetSummaryAsync_EducationAndFashionScopes_ShouldFilterPeopleAndOmitUnrelatedSegment()
    {
        await using var db = CreateDb();
        var company = new Company { Code = "MOLI", Name = "MOLI Group" };
        var buCsca = new BusinessUnit { CompanyId = company.Id, Code = "CSCA", Name = "MOLI CSCA" };
        var buFashion = new BusinessUnit { CompanyId = company.Id, Code = "FASHION", Name = "MOLI Fashion" };
        db.AddRange(company, buCsca, buFashion);

        db.Employees.AddRange(
            new Employee { CompanyId = company.Id, BusinessUnitId = buCsca.Id, EmployeeCode = "E1", FullName = "Edu 1", Status = "Active" },
            new Employee { CompanyId = company.Id, BusinessUnitId = buCsca.Id, EmployeeCode = "E2", FullName = "Edu 2", Status = "Active" },
            new Employee { CompanyId = company.Id, BusinessUnitId = buFashion.Id, EmployeeCode = "F1", FullName = "Fashion 1", Status = "Active" });
        await db.SaveChangesAsync();

        var service = CreateService(db, MockUser(company.Id));

        var eduResult = await service.GetSummaryAsync("education", null, CancellationToken.None);
        eduResult.Succeeded.Should().BeTrue();
        eduResult.Value!.Education.Should().NotBeNull();
        eduResult.Value.Fashion.Should().BeNull();
        eduResult.Value.People!.TotalEmployees.Should().Be(2);

        var fashionResult = await service.GetSummaryAsync("fashion", null, CancellationToken.None);
        fashionResult.Succeeded.Should().BeTrue();
        fashionResult.Value!.Fashion.Should().NotBeNull();
        fashionResult.Value.Education.Should().BeNull();
        fashionResult.Value.People!.TotalEmployees.Should().Be(1);
    }

    [Fact]
    public async Task GetSummaryAsync_ShouldRespectRbacPermissionsPerSection()
    {
        await using var db = CreateDb();
        var company = new Company { Code = "MOLI", Name = "MOLI Group" };
        var buCsca = new BusinessUnit { CompanyId = company.Id, Code = "CSCA", Name = "MOLI CSCA" };
        db.AddRange(company, buCsca);
        db.Courses.Add(new Course { CompanyId = company.Id, BusinessUnitId = buCsca.Id, Title = "Course A", CourseSourceId = "ca" });
        db.Employees.Add(new Employee { CompanyId = company.Id, BusinessUnitId = buCsca.Id, EmployeeCode = "E1", FullName = "Emp", Status = "Active" });
        await db.SaveChangesAsync();

        // Only CoursesView granted — all other sections must be null
        var limitedUser = MockUser(company.Id, permissions: [Permissions.CoursesView]);
        var service = CreateService(db, limitedUser);

        var result = await service.GetSummaryAsync("company", null, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var dto = result.Value!;
        dto.FinanceOverview.Should().BeNull();
        dto.Sync.Should().BeNull();
        dto.DeadLetters.Should().BeNull();
        dto.People.Should().BeNull();
        dto.Attendance.Should().BeNull();
        dto.Education.Should().NotBeNull();
        dto.Education!.CoursesCount.Should().Be(1);
        dto.Education.QuestionsCount.Should().BeNull();
        dto.Education.CustomersCount.Should().BeNull();
        dto.Education.Classes.Should().BeNull();
        dto.Fashion.Should().NotBeNull();
        dto.Fashion!.ProductsCount.Should().BeNull();
        dto.Fashion.OrdersCount.Should().BeNull();
        dto.Fashion.Inventory.Should().BeNull();
    }
}
