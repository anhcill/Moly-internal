using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class CscaEntityConfigurations :
    IEntityTypeConfiguration<CscaClass>,
    IEntityTypeConfiguration<CscaClassStudent>,
    IEntityTypeConfiguration<CscaClassStaff>,
    IEntityTypeConfiguration<CscaClassroom>,
    IEntityTypeConfiguration<CscaClassSchedule>,
    IEntityTypeConfiguration<CscaLessonSession>,
    IEntityTypeConfiguration<CscaLessonAttendance>,
    IEntityTypeConfiguration<InterviewCustomer>,
    IEntityTypeConfiguration<ProfitAllocation>,
    IEntityTypeConfiguration<MolyVipGrantLog>
{
    // CSCA & Interview
    public void Configure(EntityTypeBuilder<CscaClass> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => new { c.CompanyId, c.Code }).IsUnique();
        builder.HasIndex(c => new { c.CompanyId, c.BusinessUnitId, c.IsDeleted });
        builder.Property(c => c.Code).HasMaxLength(100).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(200).IsRequired();
        builder.Property(c => c.TuitionFee).HasPrecision(18, 2);
        builder.Property(c => c.IsTrial).HasDefaultValue(false);
        builder.Property(c => c.ClassType).HasMaxLength(20).HasDefaultValue("LIVE").IsRequired();
        builder.Property(c => c.MolySubjectCode).HasMaxLength(32);
        builder.Property(c => c.RecordingContentMode).HasMaxLength(20);
        builder.Property(c => c.CurriculumExcludedSessionIdsJson).HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.HasIndex(c => c.SourceClassId);
        builder.HasIndex(c => c.CurriculumSourceClassId);
        builder.HasOne(c => c.Course).WithMany(c => c.CscaClasses).HasForeignKey(c => c.CourseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.SourceClass).WithMany(c => c.RecordingClasses).HasForeignKey(c => c.SourceClassId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.CurriculumSourceClass).WithMany(c => c.CurriculumLinkedRecordingClasses)
            .HasForeignKey(c => c.CurriculumSourceClassId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(c => !c.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaClassStudent> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.StudentCode).HasMaxLength(50);
        builder.HasIndex(s => s.StudentCode);
        builder.HasIndex(s => new { s.ClassId, s.PaymentStatus });
        builder.HasIndex(s => s.Email);
        builder.Property(s => s.StudentName).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Hometown).HasMaxLength(200);
        builder.Property(s => s.DiscountAmount).HasPrecision(18, 2);
        builder.Property(s => s.DiscountNote).HasMaxLength(500);
        builder.Property(s => s.PaidAmount).HasPrecision(18, 2);
        builder.Property(s => s.DebtDueDate);
        builder.Property(s => s.PaymentStatus).HasConversion<string>();
        builder.HasOne(s => s.Class).WithMany(c => c.Students).HasForeignKey(s => s.ClassId);
        builder.HasQueryFilter(s => !s.Class.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaClassStaff> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => new { s.ClassId, s.EmployeeId }).IsUnique();
        builder.HasIndex(s => new { s.EmployeeId, s.ClassId });
        builder.Property(s => s.CompensationRate).HasPrecision(18, 2);
        builder.HasOne(s => s.Class).WithMany(c => c.Staff).HasForeignKey(s => s.ClassId);
        builder.HasOne(s => s.Employee).WithMany().HasForeignKey(s => s.EmployeeId);
        builder.HasQueryFilter(s => !s.Class.IsDeleted && !s.Employee.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaClassSchedule> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.DayOfWeek).IsRequired();
        builder.Property(s => s.StartTime).IsRequired();
        builder.Property(s => s.EndTime).IsRequired();
        builder.Property(s => s.Room).HasMaxLength(200);
        builder.Property(s => s.MeetingUrl).HasMaxLength(1000);
        builder.Property(s => s.Notes).HasMaxLength(1000);
        builder.Property(s => s.ExternalSource).HasMaxLength(100);
        builder.Property(s => s.ExternalScheduleId).HasMaxLength(128);
        builder.Property(s => s.Title).HasMaxLength(255);
        builder.Property(s => s.Timezone).HasMaxLength(64).IsRequired();
        builder.Property(s => s.Status).HasMaxLength(30).IsRequired();
        builder.HasIndex(s => new { s.ClassId, s.DayOfWeek, s.StartTime, s.EndTime }).IsUnique();
        builder.HasIndex(s => new { s.ExternalSource, s.ExternalScheduleId }).IsUnique()
            .HasFilter("external_source IS NOT NULL AND external_schedule_id IS NOT NULL");
        builder.HasOne(s => s.Class).WithMany(c => c.Schedules).HasForeignKey(s => s.ClassId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.Classroom).WithMany(c => c.Schedules).HasForeignKey(s => s.ClassroomId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasQueryFilter(s => !s.Class.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaClassroom> builder)
    {
        builder.HasKey(room => room.Id);
        builder.HasIndex(room => new { room.CompanyId, room.Code }).IsUnique();
        builder.Property(room => room.Code).HasMaxLength(50).IsRequired();
        builder.Property(room => room.Name).HasMaxLength(200).IsRequired();
        builder.Property(room => room.Location).HasMaxLength(300);
        builder.HasQueryFilter(room => !room.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaLessonSession> builder)
    {
        builder.HasKey(session => session.Id);
        builder.Property(session => session.LessonDate).IsRequired();
        builder.Property(session => session.StartTime).IsRequired();
        builder.Property(session => session.EndTime).IsRequired();
        builder.Property(session => session.Status).HasMaxLength(30).IsRequired();
        builder.Property(session => session.SessionKind).HasMaxLength(30).HasDefaultValue("Regular").IsRequired();
        builder.Property(session => session.IsPayable).HasDefaultValue(true);
        builder.Property(session => session.CancelReason).HasMaxLength(2000);
        builder.Property(session => session.CancelledBy).HasMaxLength(200);
        builder.Property(session => session.MeetingUrl).HasMaxLength(1000);
        builder.Property(session => session.Notes).HasMaxLength(1000);
        builder.Property(session => session.ExternalSource).HasMaxLength(100);
        builder.Property(session => session.ExternalSessionId).HasMaxLength(128);
        builder.HasIndex(session => new { session.ClassId, session.LessonDate, session.StartTime, session.EndTime }).IsUnique();
        builder.HasIndex(session => new { session.ExternalSource, session.ExternalSessionId }).IsUnique()
            .HasFilter("external_source IS NOT NULL AND external_session_id IS NOT NULL");
        builder.HasIndex(session => new { session.ClassroomId, session.LessonDate, session.StartTime, session.EndTime });
        builder.HasOne(session => session.Class).WithMany(cls => cls.LessonSessions).HasForeignKey(session => session.ClassId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(session => session.Schedule).WithMany(schedule => schedule.LessonSessions).HasForeignKey(session => session.ScheduleId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(session => session.Classroom).WithMany(room => room.LessonSessions).HasForeignKey(session => session.ClassroomId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(session => session.ReplacementForSession).WithMany(session => session.ReplacementSessions)
            .HasForeignKey(session => session.ReplacementForSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(session => session.ReplacementForSessionId).IsUnique()
            .HasFilter("replacement_for_session_id IS NOT NULL AND status <> 'Cancelled'");
        builder.HasQueryFilter(session => !session.Class.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<CscaLessonAttendance> builder)
    {
        builder.HasKey(attendance => attendance.Id);
        builder.Property(attendance => attendance.Status).HasMaxLength(30).IsRequired();
        builder.Property(attendance => attendance.Notes).HasMaxLength(1000);
        builder.HasIndex(attendance => new { attendance.LessonSessionId, attendance.StudentId }).IsUnique();
        builder.HasOne(attendance => attendance.LessonSession).WithMany(session => session.Attendances).HasForeignKey(attendance => attendance.LessonSessionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(attendance => attendance.Student).WithMany(student => student.LessonAttendances).HasForeignKey(attendance => attendance.StudentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(attendance => !attendance.LessonSession.Class.IsDeleted && !attendance.Student.Class.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<InterviewCustomer> builder)
    {
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => new { i.SourceSystem, i.SourceId }).IsUnique();
        builder.Property(i => i.FullName).HasMaxLength(200).IsRequired();
        builder.Property(i => i.PaidAmount).HasPrecision(18, 2);
        builder.Property(i => i.Status).HasConversion<string>();
    }

    public void Configure(EntityTypeBuilder<ProfitAllocation> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.IncomeAmount).HasPrecision(18, 2);
        builder.Property(p => p.ExpenseAmount).HasPrecision(18, 2);
        builder.HasIndex(p => new { p.ReferenceType, p.ReferenceId }).IsUnique();
        builder.HasIndex(p => new { p.CompanyId, p.ReferenceType, p.ReferenceId });
    }

    public void Configure(EntityTypeBuilder<MolyVipGrantLog> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudentEmail).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StudentName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.GrantedSubjectsJson).HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.Property(x => x.Tier).HasMaxLength(20).HasDefaultValue("vip").IsRequired();
        builder.Property(x => x.Mode).HasMaxLength(32).HasDefaultValue("GrantedImmediate").IsRequired();
        builder.Property(x => x.SourceClassCodes).HasMaxLength(500);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.MolyPendingGrantIdsJson).HasMaxLength(500);
        builder.Property(x => x.PerformedBy).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ErrorMessage).HasMaxLength(1000);
        builder.HasIndex(x => new { x.CompanyId, x.CreatedAt });
        builder.HasIndex(x => x.StudentEmail);
    }

}
