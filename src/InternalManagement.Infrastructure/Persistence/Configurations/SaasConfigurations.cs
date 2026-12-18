using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.Saas;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class SaasConfigurations :
    IEntityTypeConfiguration<SaasPlan>,
    IEntityTypeConfiguration<TenantSubscription>,
    IEntityTypeConfiguration<TenantInvoice>
{
    public void Configure(EntityTypeBuilder<SaasPlan> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.Code).IsUnique();
        builder.Property(p => p.Code).HasMaxLength(40).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(120).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(500);
        builder.Property(p => p.MonthlyPrice).HasPrecision(18, 2);
        builder.Property(p => p.YearlyPrice).HasPrecision(18, 2);
        builder.Property(p => p.IncludedModulesJson).HasMaxLength(1000).IsRequired();
    }

    public void Configure(EntityTypeBuilder<TenantSubscription> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.CompanyId).IsUnique();
        builder.Property(s => s.BillingCycle).HasMaxLength(32).IsRequired();
        builder.Property(s => s.Status).HasMaxLength(32).IsRequired();
        builder.Property(s => s.Notes).HasMaxLength(500);
        builder.HasOne(s => s.Company).WithMany().HasForeignKey(s => s.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.Plan).WithMany(p => p.Subscriptions).HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(s => !s.Company.IsDeleted);
    }

    public void Configure(EntityTypeBuilder<TenantInvoice> builder)
    {
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => i.InvoiceNumber).IsUnique();
        builder.HasIndex(i => i.PaymentReference);
        builder.HasIndex(i => new { i.CompanyId, i.Status });
        builder.Property(i => i.BillingCycle).HasMaxLength(32).IsRequired();
        builder.Property(i => i.InvoiceNumber).HasMaxLength(40).IsRequired();
        builder.Property(i => i.Amount).HasPrecision(18, 2);
        builder.Property(i => i.Status).HasMaxLength(32).IsRequired();
        builder.Property(i => i.PaymentReference).HasMaxLength(100).IsRequired();
        builder.Property(i => i.PaymentChannel).HasMaxLength(64).IsRequired();
        builder.Property(i => i.CustomerTransferNote).HasMaxLength(500);
        builder.Property(i => i.SePayReferenceCode).HasMaxLength(120);
        builder.HasOne(i => i.Company).WithMany().HasForeignKey(i => i.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.Subscription).WithMany(s => s.Invoices).HasForeignKey(i => i.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.TargetPlan).WithMany().HasForeignKey(i => i.TargetPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(i => !i.Company.IsDeleted);
    }
}
