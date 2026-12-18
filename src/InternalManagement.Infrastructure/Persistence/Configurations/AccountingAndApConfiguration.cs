using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.Finance;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class ChartOfAccountConfiguration : IEntityTypeConfiguration<ChartOfAccount>
{
    public void Configure(EntityTypeBuilder<ChartOfAccount> builder)
    {
        builder.ToTable("chart_of_accounts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AccountCode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.AccountName).HasMaxLength(180).IsRequired();
        builder.Property(x => x.AccountType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.ParentCode).HasMaxLength(20);
        builder.HasIndex(x => new { x.CompanyId, x.AccountCode }).IsUnique();
    }
}

public sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        builder.ToTable("journal_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EntryNumber).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500).IsRequired();
        builder.Property(x => x.ReferenceType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(24).IsRequired();
        builder.Property(x => x.TotalDebit).HasColumnType("numeric(18,2)");
        builder.Property(x => x.TotalCredit).HasColumnType("numeric(18,2)");
        builder.HasIndex(x => new { x.CompanyId, x.EntryDate });
        builder.HasIndex(x => new { x.CompanyId, x.ReferenceType, x.ReferenceId });
    }
}

public sealed class JournalLineConfiguration : IEntityTypeConfiguration<JournalLine>
{
    public void Configure(EntityTypeBuilder<JournalLine> builder)
    {
        builder.ToTable("journal_lines");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AccountCode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.DebitAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.CreditAmount).HasColumnType("numeric(18,2)");

        builder.HasOne(x => x.JournalEntry)
            .WithMany(e => e.Lines)
            .HasForeignKey(x => x.JournalEntryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SupplierPayableConfiguration : IEntityTypeConfiguration<SupplierPayable>
{
    public void Configure(EntityTypeBuilder<SupplierPayable> builder)
    {
        builder.ToTable("supplier_payables");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BillNumber).HasMaxLength(64).IsRequired();
        builder.Property(x => x.TotalAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.PaidAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.Status).HasMaxLength(24).IsRequired();
        builder.Property(x => x.PaymentReference).HasMaxLength(120);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasOne(x => x.Supplier)
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.DueDate });
    }
}

public sealed class EInvoiceDocumentConfiguration : IEntityTypeConfiguration<EInvoiceDocument>
{
    public void Configure(EntityTypeBuilder<EInvoiceDocument> builder)
    {
        builder.ToTable("e_invoice_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ProviderName).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SourceEntityType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.InvoiceSerial).HasMaxLength(32).IsRequired();
        builder.Property(x => x.InvoiceNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.LookupCode).HasMaxLength(64);
        builder.Property(x => x.BuyerName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.BuyerTaxCode).HasMaxLength(32);
        builder.Property(x => x.BuyerEmail).HasMaxLength(180);
        builder.Property(x => x.SubTotal).HasColumnType("numeric(18,2)");
        builder.Property(x => x.VatRate).HasColumnType("numeric(6,2)");
        builder.Property(x => x.VatAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.TotalAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.Status).HasMaxLength(24).IsRequired();
        builder.Property(x => x.XmlUrl).HasMaxLength(500);
        builder.Property(x => x.PdfUrl).HasMaxLength(500);
        builder.Property(x => x.CancelReason).HasMaxLength(500);

        builder.HasIndex(x => new { x.CompanyId, x.Status, x.CreatedAt });
    }
}
