using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.HrPayroll;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("leave_requests");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.LeaveType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.TotalDays).HasColumnType("numeric(6,2)");
        builder.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RejectionReason).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(120);
        builder.Property(x => x.UpdatedBy).HasMaxLength(120);

        builder.HasOne(x => x.Employee)
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.StartDate });
        builder.HasIndex(x => new { x.CompanyId, x.Status });
    }
}

public sealed class OvertimeRequestConfiguration : IEntityTypeConfiguration<OvertimeRequest>
{
    public void Configure(EntityTypeBuilder<OvertimeRequest> builder)
    {
        builder.ToTable("overtime_requests");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Hours).HasColumnType("numeric(6,2)");
        builder.Property(x => x.Multiplier).HasColumnType("numeric(4,2)");
        builder.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RejectionReason).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(120);
        builder.Property(x => x.UpdatedBy).HasMaxLength(120);

        builder.HasOne(x => x.Employee)
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.WorkDate });
        builder.HasIndex(x => new { x.CompanyId, x.Status });
    }
}

public sealed class EmployeeContractConfiguration : IEntityTypeConfiguration<EmployeeContract>
{
    public void Configure(EntityTypeBuilder<EmployeeContract> builder)
    {
        builder.ToTable("employee_contracts");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ContractNumber).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ContractType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.SignedSalary).HasColumnType("numeric(18,2)");
        builder.Property(x => x.Status).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(120);
        builder.Property(x => x.UpdatedBy).HasMaxLength(120);
        builder.Property(x => x.DeletedBy).HasMaxLength(120);

        builder.HasOne(x => x.Employee)
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.HasIndex(x => new { x.CompanyId, x.ContractNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.EndDate });
    }
}
