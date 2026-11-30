using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Services;

namespace InternalManagement.UnitTests.CscaInterview;

public partial class CscaServiceTests
{
    [Fact]
    public async Task AssignTeacher_WithZeroRate_ShouldInheritEmployeePartTimeRateAndClearWebOverride()
    {
        using var db = CreateInMemoryDb();
        var course = new Course { CourseSourceId = "csca-rate-inherit", Title = "CSCA Inherit Rate" };
        var cls = new CscaClass { Course = course, Code = "CSCA-RATE-01", Name = "Lớp kế thừa lương HR" };
        var teacher = new Employee
        {
            EmployeeCode = "GV-RATE-01",
            FullName = "Giảng viên hệ thống",
            Email = "teacher.rate@example.com",
            EmploymentType = EmploymentType.PART_TIME,
            PartTimeCalculationMethod = PartTimeCalculationMethod.HOURLY,
            PartTimeUnitRate = 250_000m
        };
        db.AddRange(course, cls, teacher, new LmsCourseLink
        {
            Course = course,
            ExternalCourseId = course.CourseSourceId,
            Status = IntegrationStatus.Success
        });
        await db.SaveChangesAsync();
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance,
            integrationDb: db);

        var result = await service.AssignStaffAsync(
            cls.Id,
            new AssignStaffRequest(teacher.Id, "Teacher", 0m),
            CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.Value!.CompensationRate.Should().Be(250_000m);
        var savedAssignment = await db.CscaClassStaffs.SingleAsync(item => item.ClassId == cls.Id && item.EmployeeId == teacher.Id);
        savedAssignment.CompensationRate.Should().Be(250_000m);

        var commands = await db.IntegrationOutboxes.OrderBy(item => item.CreatedAt).ToListAsync();
        var teacherPayload = GetManagementPayload(commands.Single(item => GetManagementEventType(item) == "teacher.upserted"));
        teacherPayload.GetProperty("hourlyRate").GetDecimal().Should().Be(250_000m);

        var assignPayload = GetManagementPayload(commands.Single(item => GetManagementEventType(item) == "class.teacher.assigned"));
        assignPayload.GetProperty("hourlyRateOverride").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AssignTeacher_WithCustomRate_ShouldSendHourlyRateOverrideToWeb()
    {
        using var db = CreateInMemoryDb();
        var course = new Course { CourseSourceId = "csca-rate-override", Title = "CSCA Override Rate" };
        var cls = new CscaClass { Course = course, Code = "CSCA-RATE-02", Name = "Lớp điều chỉnh lương riêng" };
        var teacher = new Employee
        {
            EmployeeCode = "GV-RATE-02",
            FullName = "Giảng viên mức riêng",
            Email = "teacher.override@example.com",
            EmploymentType = EmploymentType.PART_TIME,
            PartTimeCalculationMethod = PartTimeCalculationMethod.HOURLY,
            PartTimeUnitRate = 250_000m
        };
        db.AddRange(course, cls, teacher, new LmsCourseLink
        {
            Course = course,
            ExternalCourseId = course.CourseSourceId,
            Status = IntegrationStatus.Success
        });
        await db.SaveChangesAsync();
        var service = new CscaService(db, new CurrentUserService(null!), NullLogger<CscaService>.Instance,
            integrationDb: db);

        var result = await service.AssignStaffAsync(
            cls.Id,
            new AssignStaffRequest(teacher.Id, "Teacher", 320_000m),
            CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.Value!.CompensationRate.Should().Be(320_000m);

        var assignCommand = await db.IntegrationOutboxes
            .OrderBy(item => item.CreatedAt)
            .ToListAsync();
        var assignPayload = GetManagementPayload(assignCommand.Single(item => GetManagementEventType(item) == "class.teacher.assigned"));
        assignPayload.GetProperty("hourlyRateOverride").GetDecimal().Should().Be(320_000m);

        // Resetting class rate back to HR system rate clears the Web LMS override.
        var updateResult = await service.UpdateStaffAsync(
            cls.Id,
            result.Value.Id,
            new UpdateCscaStaffRequest("Teacher", 0m),
            CancellationToken.None);
        updateResult.Succeeded.Should().BeTrue();
        updateResult.Value!.CompensationRate.Should().Be(250_000m);

        var latestAssignPayload = GetManagementPayload(
            (await db.IntegrationOutboxes.OrderBy(item => item.CreatedAt).ToListAsync())
            .Last(item => GetManagementEventType(item) == "class.teacher.assigned"));
        latestAssignPayload.GetProperty("hourlyRateOverride").ValueKind.Should().Be(JsonValueKind.Null);
    }
}
