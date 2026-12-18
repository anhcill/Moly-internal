using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.Crm;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class CrmLeadConfiguration : IEntityTypeConfiguration<CrmLead>
{
    public void Configure(EntityTypeBuilder<CrmLead> builder)
    {
        builder.ToTable("crm_leads");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.LeadCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.FullName).HasMaxLength(180).IsRequired();
        builder.Property(x => x.Phone).HasMaxLength(40);
        builder.Property(x => x.Email).HasMaxLength(180);
        builder.Property(x => x.Source).HasMaxLength(40).IsRequired();
        builder.Property(x => x.InterestType).HasMaxLength(40).IsRequired();
        builder.Property(x => x.InterestedSubjectCode).HasMaxLength(50);
        builder.Property(x => x.Stage).HasMaxLength(32).IsRequired();
        builder.Property(x => x.EstimatedValue).HasColumnType("numeric(18,2)");
        builder.Property(x => x.CommissionAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.LostReason).HasMaxLength(300);
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.ConvertedEntityType).HasMaxLength(64);
        builder.Property(x => x.CreatedBy).HasMaxLength(120);
        builder.Property(x => x.UpdatedBy).HasMaxLength(120);
        builder.Property(x => x.DeletedBy).HasMaxLength(120);

        builder.HasOne(x => x.Party)
            .WithMany()
            .HasForeignKey(x => x.PartyId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.AssignedEmployee)
            .WithMany()
            .HasForeignKey(x => x.AssignedEmployeeId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.HasIndex(x => new { x.CompanyId, x.BusinessSegment, x.Stage });
        builder.HasIndex(x => new { x.CompanyId, x.LeadCode }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.NextFollowUpAt });
        builder.HasIndex(x => new { x.CompanyId, x.AssignedEmployeeId });
    }
}

public sealed class CrmLeadActivityConfiguration : IEntityTypeConfiguration<CrmLeadActivity>
{
    public void Configure(EntityTypeBuilder<CrmLeadActivity> builder)
    {
        builder.ToTable("crm_lead_activities");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ActivityType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Content).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(120);

        builder.HasOne(x => x.Lead)
            .WithMany(l => l.Activities)
            .HasForeignKey(x => x.LeadId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.LeadId, x.CreatedAt });
        builder.HasIndex(x => new { x.CompanyId, x.CreatedAt });
    }
}
