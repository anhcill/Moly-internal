using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Integration;
using InternalManagement.Infrastructure.Persistence;
using InternalManagement.Infrastructure.Services;

namespace InternalManagement.UnitTests.CscaInterview;

public partial class CscaServiceTests
{
    [Fact]
    public async Task EnrollStudent_InLinkedClass_ShouldQueueAutomaticRosterAndAccessSync()
    {
        using var db = CreateInMemoryDb();
        var course = new Course { CourseSourceId = "csca-linked", Title = "CSCA Linked" };
        var cls = new CscaClass
        {
            Course = course,
            CourseId = course.Id,
            Code = "CSCA-LINKED",
            Name = "Lớp đã liên kết",
            TuitionFee = 2_000_000m
        };
        db.AddRange(course, cls, new LmsCourseLink
        {
            Course = course,
            CourseId = course.Id,
            ExternalCourseId = course.CourseSourceId,
            Status = IntegrationStatus.Success
        });
        await db.SaveChangesAsync();
        var accessLifecycle = new LmsAccessLifecycleService(db, NullLogger<LmsAccessLifecycleService>.Instance);
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance,
            lmsAccessLifecycleService: accessLifecycle, integrationDb: db);

        var result = await service.EnrollStudentAsync(cls.Id,
            new EnrollStudentRequest("Học viên tự đồng bộ", "student.sync@example.com", "0901234567",
                2_000_000m, PaymentStatus.Paid), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        (await db.IntegrationOutboxes.Select(item => item.EventType).ToListAsync()).Should().BeEquivalentTo([
            LmsOutboxEventTypes.StudentProvisionRequested,
            LmsOutboxEventTypes.ManagementEventRequested,
            LmsOutboxEventTypes.ManagementEventRequested,
            LmsOutboxEventTypes.StudentAccessRequested
        ]);
        var rosterCommands = await db.IntegrationOutboxes
            .Where(item => item.EventType == LmsOutboxEventTypes.ManagementEventRequested)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync();
        rosterCommands.Select(GetManagementEventType)
            .Should().Equal("student.provisioned", "class.membership.changed");
    }

    [Fact]
    public async Task UpdateStudentEmail_InLinkedClass_ShouldQueueProvisionWithNewEmail()
    {
        using var db = CreateInMemoryDb();
        var course = new Course { CourseSourceId = "student-email-sync", Title = "CSCA Student Email" };
        var cls = new CscaClass
        {
            Course = course,
            Code = "CSCA-STUDENT-EMAIL",
            Name = "Lớp đổi email học viên",
            TuitionFee = 2_000_000m
        };
        db.AddRange(course, cls, new LmsCourseLink
        {
            Course = course,
            ExternalCourseId = course.CourseSourceId,
            Status = IntegrationStatus.Success
        });
        await db.SaveChangesAsync();
        var accessLifecycle = new LmsAccessLifecycleService(db, NullLogger<LmsAccessLifecycleService>.Instance);
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance,
            lmsAccessLifecycleService: accessLifecycle, integrationDb: db);
        var enrolled = await service.EnrollStudentAsync(cls.Id,
            new EnrollStudentRequest("Học viên đổi email", "old.student@example.com", "0901234567",
                2_000_000m, PaymentStatus.Paid), CancellationToken.None);
        db.IntegrationOutboxes.RemoveRange(db.IntegrationOutboxes);
        await db.SaveChangesAsync();

        var updated = await service.UpdateStudentPaymentAsync(cls.Id, enrolled.Value!.Id,
            new UpdateStudentPaymentRequest(2_000_000m, PaymentStatus.Paid,
                StudentName: "Học viên đổi email", Email: "new.student@example.com", PhoneNumber: "0901234567"),
            CancellationToken.None);

        updated.Succeeded.Should().BeTrue();
        var rosterCommands = await db.IntegrationOutboxes
            .Where(item => item.EventType == LmsOutboxEventTypes.ManagementEventRequested)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync();
        rosterCommands.Select(GetManagementEventType)
            .Should().Equal("student.provisioned", "class.membership.changed");
        GetManagementPayload(rosterCommands[0]).GetProperty("email").GetString()
            .Should().Be("new.student@example.com");
    }

    [Fact]
    public async Task EnrollStudent_SameStudentInSecondClass_WithPartyResolver_ShouldSucceed()
    {
        using var db = CreateInMemoryDb();
        db.Companies.Add(new Company { Code = "MOLI", Name = "Moli Group" });
        await db.SaveChangesAsync();
        var currentUser = new CurrentUserService(null!);
        var partyResolver = new PartyResolver(db);
        var documentRegistry = new BusinessDocumentRegistry(db);
        var service = new CscaService(db, currentUser, NullLogger<CscaService>.Instance, partyResolver, documentRegistry);

        var class1 = await service.CreateClassAsync(
            new CreateCscaClassRequest("CSCA-C01", "Lớp 1", "Batch 1", string.Empty, 3_000_000m), CancellationToken.None);
        var class2 = await service.CreateClassAsync(
            new CreateCscaClassRequest("CSCA-C02", "Lớp 2", "Batch 1", string.Empty, 3_000_000m), CancellationToken.None);

        var enroll1 = await service.EnrollStudentAsync(class1.Value!.Id, new EnrollStudentRequest(
            "Học Viên Trùng", "trung@test.com", "0912345678", 3_000_000m, PaymentStatus.Paid,
            DiscountAmount: 0), CancellationToken.None);
        enroll1.Succeeded.Should().BeTrue();

        var enroll2 = await service.EnrollStudentAsync(class2.Value!.Id, new EnrollStudentRequest(
            "Học Viên Trùng", "trung@test.com", "0912345678", 2_900_000m, PaymentStatus.Paid,
            DiscountAmount: 100_000m), CancellationToken.None);

        enroll2.Succeeded.Should().BeTrue();
        enroll2.Value.Should().NotBeNull();
        enroll2.Value!.StudentName.Should().Be("Học Viên Trùng");
        (await db.CscaClassStudents.CountAsync()).Should().Be(2);
        (await db.Parties.CountAsync()).Should().Be(1);
        (await db.PartyExternalIdentities.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task EnrollStudent_WithDuplicateEmailOrPhoneInSameClass_ShouldFail()
    {
        using var db = CreateInMemoryDb();
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance);
        var classResult = await service.CreateClassAsync(
            new CreateCscaClassRequest("CSCA-DUP", "Lớp chống trùng", "Batch 1", string.Empty, 0),
            CancellationToken.None);

        var first = await service.EnrollStudentAsync(classResult.Value!.Id,
            new EnrollStudentRequest("Học viên đầu", "Student@Test.com", "0901 234 567", 0, PaymentStatus.Paid),
            CancellationToken.None);
        var duplicateEmail = await service.EnrollStudentAsync(classResult.Value.Id,
            new EnrollStudentRequest("Trùng email", " student@test.com ", "0988000000"),
            CancellationToken.None);
        var duplicatePhone = await service.EnrollStudentAsync(classResult.Value.Id,
            new EnrollStudentRequest("Trùng điện thoại", "other@test.com", "0901-234-567"),
            CancellationToken.None);

        first.Succeeded.Should().BeTrue();
        first.Value!.PaymentStatus.Should().Be(PaymentStatus.Paid);
        first.Value.PaidAmount.Should().Be(0);
        duplicateEmail.Succeeded.Should().BeFalse();
        duplicateEmail.Errors.Should().ContainSingle(error => error.Contains("Email") && error.Contains("trong lớp này"));
        duplicatePhone.Succeeded.Should().BeFalse();
        duplicatePhone.Errors.Should().ContainSingle(error => error.Contains("Số điện thoại") && error.Contains("trong lớp này"));
        (await db.CscaClassStudents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task UpdateStudent_ToDuplicateContactInSameClass_ShouldFail()
    {
        using var db = CreateInMemoryDb();
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance);
        var classResult = await service.CreateClassAsync(
            new CreateCscaClassRequest("CSCA-DUP-UPD", "Lớp sửa chống trùng", "Batch 1", string.Empty, 1_000_000m),
            CancellationToken.None);
        var first = await service.EnrollStudentAsync(classResult.Value!.Id,
            new EnrollStudentRequest("Học viên một", "one@test.com", "0911111111"), CancellationToken.None);
        var second = await service.EnrollStudentAsync(classResult.Value.Id,
            new EnrollStudentRequest("Học viên hai", "two@test.com", "0922222222"), CancellationToken.None);

        var duplicate = await service.UpdateStudentPaymentAsync(classResult.Value.Id, second.Value!.Id,
            new UpdateStudentPaymentRequest(0, PaymentStatus.Pending,
                StudentName: "Học viên hai", Email: "ONE@test.com", PhoneNumber: "0922222222"),
            CancellationToken.None);

        first.Succeeded.Should().BeTrue();
        duplicate.Succeeded.Should().BeFalse();
        duplicate.Errors.Should().ContainSingle(error => error.Contains("Email") && error.Contains("Học viên một"));
    }
}
