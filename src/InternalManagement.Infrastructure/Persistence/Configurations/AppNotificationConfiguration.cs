using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.Notifications;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class AppNotificationConfiguration : IEntityTypeConfiguration<AppNotification>
{
    public void Configure(EntityTypeBuilder<AppNotification> builder)
    {
        builder.HasKey(n => n.Id);
        builder.HasIndex(n => new { n.CompanyId, n.IsRead, n.CreatedAt });
        builder.HasIndex(n => new { n.CompanyId, n.DedupKey });
        builder.Property(n => n.Category).HasMaxLength(40).IsRequired();
        builder.Property(n => n.Severity).HasMaxLength(24).IsRequired();
        builder.Property(n => n.Title).HasMaxLength(200).IsRequired();
        builder.Property(n => n.Message).HasMaxLength(1000).IsRequired();
        builder.Property(n => n.TargetType).HasMaxLength(64);
        builder.Property(n => n.TargetId).HasMaxLength(100);
        builder.Property(n => n.DedupKey).HasMaxLength(160);
        builder.HasOne(n => n.Company).WithMany().HasForeignKey(n => n.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(n => !n.Company.IsDeleted);
    }
}
